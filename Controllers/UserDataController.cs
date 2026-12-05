using Jellystat_API_Core.Attributes;
using Jellystat_API_Core.Data;
using Jellystat_API_Core.Data.Schema;
using Jellystat_API_Core.Extensions;
using Jellystat_API_Core.Models.Jellystat;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellystat_API_Core.Controllers
{
    /// <summary>
    /// Free-form per-user storage: any JSON value under any key the caller picks. The API never reads the
    /// values, so any client can keep whatever it needs here. Keys are only matched exactly or by prefix;
    /// by convention, clients start their keys with their own name (e.g. "jellystat-ui/dashboard-layout").
    /// Signed-in users only: API keys belong to no user and are refused.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("[controller]")]
    public partial class UserDataController : ControllerBase
    {
        public const int MaxKeyLength = 256;
        public const int MaxValueBytes = 256 * 1024;
        public const long MaxBytesPerUser = 10 * 1024 * 1024;

        private readonly ApplicationDbContext context;

        public UserDataController(ApplicationDbContext context)
        {
            this.context = context;
        }

        // Path segments of letters, digits, '.', '_' and '-', separated by single slashes
        [GeneratedRegex(@"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*$")]
        private static partial Regex KeyPattern();

        [GeneratedRegex(@"^[A-Za-z0-9._/-]+$")]
        private static partial Regex PrefixPattern();

        private record Owner(string? LocalUserId, string? UserId);

        /// <summary>
        /// Local logins are administrators and remote (Jellyfin/Emby) logins are not, the same split /Auth/Refresh
        /// relies on. Local tokens carry only the username, which can change, so it is mapped to the user's id.
        /// </summary>
        private async Task<Owner?> GetOwnerAsync()
        {
            var principal = HttpContext.User;
            if (principal.HasClaim(c => c.Type == ApiKeyDefaults.ApiKeyIdClaim)) return null;

            if (principal.IsAdministrator())
            {
                string? username = principal.GetUsername();
                if (username == null) return null;
                string? localId = await context.LocalUsers.Where(u => u.Username == username).Select(u => u.Id).FirstOrDefaultAsync();
                return localId == null ? null : new Owner(localId, null);
            }

            // Tokens issued before the userId claim existed have none until their next refresh
            string? userId = principal.GetClaimValue(ClaimsPrincipalExtensions.UserIdClaim);
            if (string.IsNullOrEmpty(userId)) return null;
            if (!await context.Users.AnyAsync(u => u.Id == userId)) return null;
            return new Owner(null, userId);
        }

        private IQueryable<UserData> Owned(Owner owner) => owner.LocalUserId != null
            ? context.UserData.Where(d => d.LocalUserId == owner.LocalUserId)
            : context.UserData.Where(d => d.UserId == owner.UserId);

        private static bool IsValidKey(string? key) => key != null && key.Length <= MaxKeyLength && KeyPattern().IsMatch(key);

        private static bool IsValidPrefix(string? prefix) => prefix != null && prefix.Length <= MaxKeyLength && PrefixPattern().IsMatch(prefix);

        private static string ETagFor(int version) => $"\"{version}\"";

        /// <summary>Lists the caller's keys, optionally only those starting with prefix, and optionally with their values.</summary>
        [HttpGet(Name = "ListUserData")]
        public async Task<ActionResult<List<UserDataEntry>>> List(string? prefix = null, bool includeValues = false)
        {
            var owner = await GetOwnerAsync();
            if (owner == null) return Forbid();
            if (prefix != null && !IsValidPrefix(prefix)) return BadRequest("Invalid prefix");

            var query = Owned(owner);
            if (prefix != null) query = query.Where(d => d.Key.StartsWith(prefix));

            var rows = await query
                .OrderBy(d => d.Key)
                .Select(d => new { d.Key, d.UpdatedAt, d.Size, d.Version, Value = includeValues ? d.Value : null })
                .ToListAsync();

            return rows.Select(r => new UserDataEntry
            {
                Key = r.Key,
                UpdatedAt = r.UpdatedAt,
                Size = r.Size,
                Version = r.Version,
                Value = r.Value == null ? null : JsonDocument.Parse(r.Value).RootElement.Clone()
            }).ToList();
        }

        /// <summary>Returns the value stored under key, with its version as the ETag.</summary>
        [HttpGet("{**key:minlength(1)}", Name = "GetUserData")]
        public async Task<ActionResult> Get(string key)
        {
            var owner = await GetOwnerAsync();
            if (owner == null) return Forbid();
            if (!IsValidKey(key)) return BadRequest("Invalid key");

            var row = await Owned(owner).AsNoTracking().Where(d => d.Key == key)
                .Select(d => new { d.Value, d.Version })
                .FirstOrDefaultAsync();
            if (row == null) return NotFound();

            Response.Headers.ETag = ETagFor(row.Version);
            return Content(row.Value, "application/json");
        }

        /// <summary>
        /// Creates or replaces the value under key. Send If-Match with the ETag from a read to replace only that
        /// version (412 if it has changed since), or If-Match: * to replace only an existing value.
        /// </summary>
        [HttpPut("{**key:minlength(1)}", Name = "PutUserData")]
        [RequestSizeLimit(MaxValueBytes)]
        public async Task<ActionResult<UserDataEntry>> Put(string key, [FromBody] JsonElement value)
        {
            var owner = await GetOwnerAsync();
            if (owner == null) return Forbid();
            if (!IsValidKey(key)) return BadRequest("Invalid key");

            string json = value.GetRawText();
            int size = Encoding.UTF8.GetByteCount(json);
            if (size > MaxValueBytes)
                return StatusCode(StatusCodes.Status413PayloadTooLarge, $"Values are limited to {MaxValueBytes} bytes");

            var existing = await Owned(owner).Where(d => d.Key == key).FirstOrDefaultAsync();

            string? ifMatch = Request.Headers.IfMatch.FirstOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(ifMatch))
            {
                bool matches = existing != null && (ifMatch == "*" || ifMatch == ETagFor(existing.Version));
                if (!matches) return StatusCode(StatusCodes.Status412PreconditionFailed);
            }

            long otherBytes = await Owned(owner).Where(d => d.Key != key).SumAsync(d => (long)d.Size);
            if (otherBytes + size > MaxBytesPerUser)
                return StatusCode(StatusCodes.Status413PayloadTooLarge, $"Stored data is limited to {MaxBytesPerUser} bytes per user");

            if (existing == null)
            {
                existing = new UserData
                {
                    LocalUserId = owner.LocalUserId,
                    UserId = owner.UserId,
                    Key = key,
                    Value = json,
                    Size = size,
                    Version = 1,
                    UpdatedAt = DateTime.UtcNow
                };
                context.UserData.Add(existing);
            }
            else
            {
                existing.Value = json;
                existing.Size = size;
                existing.Version++;
                existing.UpdatedAt = DateTime.UtcNow;
            }

            try
            {
                await context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another write to this key landed between our read and our update
                return StatusCode(StatusCodes.Status412PreconditionFailed);
            }
            catch (DbUpdateException)
            {
                // Another request created this key between our read and our insert
                return Conflict("The key was created by another request; read it and try again");
            }

            Response.Headers.ETag = ETagFor(existing.Version);
            return new UserDataEntry { Key = existing.Key, UpdatedAt = existing.UpdatedAt, Size = existing.Size, Version = existing.Version };
        }

        /// <summary>Deletes the value under key.</summary>
        [HttpDelete("{**key:minlength(1)}", Name = "DeleteUserData")]
        public async Task<ActionResult> Delete(string key)
        {
            var owner = await GetOwnerAsync();
            if (owner == null) return Forbid();
            if (!IsValidKey(key)) return BadRequest("Invalid key");

            int removed = await Owned(owner).Where(d => d.Key == key).ExecuteDeleteAsync();
            return removed == 0 ? NotFound() : NoContent();
        }

        /// <summary>Deletes every key starting with prefix. The prefix is required, so one call can't remove everything.</summary>
        [HttpDelete(Name = "DeleteUserDataByPrefix")]
        public async Task<ActionResult> DeleteByPrefix(string prefix)
        {
            var owner = await GetOwnerAsync();
            if (owner == null) return Forbid();
            if (!IsValidPrefix(prefix)) return BadRequest("Invalid prefix");

            int removed = await Owned(owner).Where(d => d.Key.StartsWith(prefix)).ExecuteDeleteAsync();
            return Ok(new { deleted = removed });
        }
    }
}
