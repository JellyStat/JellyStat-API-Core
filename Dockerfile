# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

# This stage is used to build the service project
# Runs on the build machine's own platform: the publish is framework-dependent and portable
# (its runtimes/ folder holds the native libs for every arch), so multi-arch images don't need an emulated SDK
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Jellystat-API-Core.csproj", "./"]
RUN dotnet restore "./Jellystat-API-Core.csproj"
COPY . .
RUN dotnet build "./Jellystat-API-Core.csproj" -c $BUILD_CONFIGURATION -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Jellystat-API-Core.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app

# Ensure files copied from the publish phase belong to the app user
COPY --from=publish --chown=$APP_UID:$APP_UID /app/publish .

# Ensure the parent /app directory, the wwwroot directory, and all files have the expected ownership
USER root
# Fonts for server-side report rendering (PNG/PDF), and the GSSAPI library Npgsql looks for when it connects; the base image has neither
RUN apt-get update \
    && apt-get install -y --no-install-recommends libfontconfig1 fonts-dejavu-core libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
COPY entrypoint.sh /app/entrypoint.sh
# a+rwX so the folders are also usable when the container is started with a custom `user:`
RUN chmod +x /app/entrypoint.sh \
    && mkdir -p /app/wwwroot /app/backups \
    && chown $APP_UID:$APP_UID /app/wwwroot /app/backups \
    && chmod -R a+rwX /app/wwwroot /app/backups

# Starts as root; entrypoint.sh drops to PUID:PGID (default: app)
ENTRYPOINT ["/app/entrypoint.sh"]
