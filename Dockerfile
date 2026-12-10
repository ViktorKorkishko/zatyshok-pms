# syntax=docker/dockerfile:1
#
# Images of the server side (report 2, 10.5): one build, three targets.
#   docker build --target api     -t zatyshok-api .
#   docker build --target worker  -t zatyshok-worker .
#   docker build --target migrate -t zatyshok-migrate .
# The image of the staff workplace is built from web/staff/Dockerfile.

ARG DOTNET_VERSION=8.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
WORKDIR /src

# The project files first: the packages are restored again only when they change, not with every change of the code.
# Directory.Build.props holds the version of the release: without it the assemblies, the log and Swagger say 1.0.0.
COPY Zatyshok.sln Directory.Build.props ./
COPY .config/dotnet-tools.json .config/
COPY src/Zatyshok.Domain/Zatyshok.Domain.csproj src/Zatyshok.Domain/
COPY src/Zatyshok.Infrastructure/Zatyshok.Infrastructure.csproj src/Zatyshok.Infrastructure/
COPY src/Zatyshok.Api/Zatyshok.Api.csproj src/Zatyshok.Api/
COPY src/Zatyshok.Worker/Zatyshok.Worker.csproj src/Zatyshok.Worker/
RUN dotnet restore src/Zatyshok.Api/Zatyshok.Api.csproj \
 && dotnet restore src/Zatyshok.Worker/Zatyshok.Worker.csproj \
 && dotnet tool restore

COPY src/ src/
RUN dotnet publish src/Zatyshok.Api -c Release --no-restore -o /out/api \
 && dotnet publish src/Zatyshok.Worker -c Release --no-restore -o /out/worker

# One idempotent SQL script of all migrations: it applies only those missing in the database,
# so the same image updates an empty database and one of the previous release.
RUN dotnet ef migrations script --idempotent --no-build --configuration Release \
        --project src/Zatyshok.Infrastructure --startup-project src/Zatyshok.Api \
        --output /out/migrate/migrations.sql

# --- API: port 8080, behind nginx -------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS api
WORKDIR /app
COPY --from=build /out/api ./
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# The non-root user of the .NET images.
USER $APP_UID
# The image has neither curl nor wget: bash asks /health over a plain TCP connection.
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=3 \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && grep -q Healthy <&3"]
ENTRYPOINT ["dotnet", "Zatyshok.Api.dll"]

# --- Worker: letters and scheduled jobs, no ports ---------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/runtime:${DOTNET_VERSION} AS worker
WORKDIR /app
COPY --from=build /out/worker ./
ENV DOTNET_ENVIRONMENT=Production
USER $APP_UID
ENTRYPOINT ["dotnet", "Zatyshok.Worker.dll"]

# --- Migrations: a one-off container that prepares the database and exits -----------------------------------------
FROM postgres:16-alpine AS migrate
COPY --from=build /out/migrate/migrations.sql /migrate/
COPY deploy/sql/roles-and-grants.sql deploy/migrate/migrate.sh /migrate/
USER postgres
ENTRYPOINT ["/bin/sh", "/migrate/migrate.sh"]
