# syntax=docker/dockerfile:1.7
# WorkIVE HCM: one image serving the API and the compiled PWA (wwwroot).

# ---- Web client ----
FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

# ---- API ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props HCM.sln ./
COPY src/HCM.Domain/HCM.Domain.csproj src/HCM.Domain/
COPY src/HCM.Application/HCM.Application.csproj src/HCM.Application/
COPY src/HCM.Infrastructure/HCM.Infrastructure.csproj src/HCM.Infrastructure/
COPY src/HCM.Migrations.PostgreSql/HCM.Migrations.PostgreSql.csproj src/HCM.Migrations.PostgreSql/
COPY src/HCM.API/HCM.API.csproj src/HCM.API/
RUN dotnet restore src/HCM.API/HCM.API.csproj
COPY src/ src/
RUN dotnet publish src/HCM.API/HCM.API.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# ---- Runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# QuestPDF renders with SkiaSharp, which needs fontconfig and a base font set.
RUN apt-get update \
 && apt-get install -y --no-install-recommends fontconfig fonts-dejavu-core fonts-noto-core curl \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /web/dist ./wwwroot
RUN mkdir -p /app/data/files && chown -R app:app /app/data
USER app
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Storage__LocalPath=/app/data/files
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD curl -fsS "http://localhost:${PORT:-8080}/health/live" || exit 1
# Listens on $PORT when the platform provides one (Railway, Cloud Run, Heroku-style hosts), otherwise 8080.
ENTRYPOINT ["sh", "-c", "export ASPNETCORE_URLS=\"http://+:${PORT:-8080}\" && exec dotnet HCM.API.dll"]
