using Jellystat_API_Core.Data.BackupsSchema;
using Microsoft.EntityFrameworkCore;

namespace Jellystat_API_Core.Data
{
    internal sealed class BackupExportSqliteContext : DbContext
    {
        public BackupExportSqliteContext(DbContextOptions<BackupExportSqliteContext> options)
            : base(options)
        {
        }

        public DbSet<BackupActivity> Activity => Set<BackupActivity>();
        public DbSet<BackupUsers> Users => Set<BackupUsers>();
        public DbSet<BackupPermissions> Permissions => Set<BackupPermissions>();
        public DbSet<BackupUserPermissions> UserPermissions => Set<BackupUserPermissions>();
        public DbSet<BackupLocalUsers> LocalUsers => Set<BackupLocalUsers>();
        public DbSet<BackupServer> Servers => Set<BackupServer>();
        public DbSet<BackupLibraries> Libraries => Set<BackupLibraries>();
        public DbSet<BackupExcludedLibraries> ExcludedLibraries => Set<BackupExcludedLibraries>();
        public DbSet<BackupLibrarySizeHistory> LibrarySizeHistory => Set<BackupLibrarySizeHistory>();
        public DbSet<BackupExcludedUsers> ExcludedUsers => Set<BackupExcludedUsers>();
        public DbSet<BackupLogs> Logs => Set<BackupLogs>();
        public DbSet<BackupUserData> UserData => Set<BackupUserData>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<BackupActivity>(entity =>
            {
                entity.ToTable("Activity");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupUsers>(entity =>
            {
                entity.ToTable("Users");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupPermissions>(entity =>
            {
                entity.ToTable("Permissions");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupUserPermissions>(entity =>
            {
                entity.ToTable("UserPermissions");
                entity.HasKey(e => new { e.PermissionId, e.UserId });
            });

            modelBuilder.Entity<BackupLocalUsers>(entity =>
            {
                entity.ToTable("LocalUsers");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupServer>(entity =>
            {
                entity.ToTable("Servers");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupLibraries>(entity =>
            {
                entity.HasKey(e => new { e.ServerId, e.Id }).HasName("Id");
                entity.Property(e => e.Id).HasColumnName("Id").IsRequired();
                entity.Property(e => e.ServerId).HasColumnName("ServerId").IsRequired();
                entity.Property(e => e.Name).IsRequired();
                entity.Property(e => e.Type).IsRequired();
                entity.Property(e => e.ImageTag).HasDefaultValue("");
                entity.Property(e => e.ImageHash).HasDefaultValue("");
                entity.Property(e => e.archived).HasDefaultValue(false);
            });

            modelBuilder.Entity<BackupExcludedLibraries>(entity =>
            {
                entity.ToTable("ExcludedLibraries");
                entity.HasKey(e => new { e.ServerId, e.LibraryId });
            });

            modelBuilder.Entity<BackupLibrarySizeHistory>(entity =>
            {
                entity.ToTable("LibrarySizeHistory");
                entity.HasKey(e => new { e.ServerId, e.LibraryId, e.Date });
            });

            modelBuilder.Entity<BackupExcludedUsers>(entity =>
            {
                entity.ToTable("ExcludedUsers");
                entity.HasKey(e => new { e.ServerId, e.UserId });
            });

            modelBuilder.Entity<BackupLogs>(entity =>
            {
                entity.ToTable("Logs");
                entity.HasKey(e => e.Id);
            });

            modelBuilder.Entity<BackupUserData>(entity =>
            {
                entity.ToTable("UserData");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).ValueGeneratedNever();
            });
        }
    }

}
