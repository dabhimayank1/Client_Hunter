# ==============================================================================
# Multi-stage Dockerfile for AI Client Hunter (Pure ASP.NET Core 9 + React SPA)
# ==============================================================================

# --- Stage 1: Build React Frontend ---
FROM node:20-alpine AS build-client
WORKDIR /src/client
COPY client/package*.json ./
RUN npm install
COPY client/ ./
RUN npm run build

# --- Stage 2: Build .NET 9 API Backend ---
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build-server
WORKDIR /src
COPY server/AiClientHunter.Api/*.csproj server/AiClientHunter.Api/
RUN dotnet restore server/AiClientHunter.Api/AiClientHunter.Api.csproj
COPY server/ server/
RUN dotnet publish server/AiClientHunter.Api/AiClientHunter.Api.csproj -c Release -o /app/publish

# Copy React build to wwwroot so ASP.NET Core serves the SPA directly
COPY --from=build-client /src/client/dist /app/publish/wwwroot

# --- Stage 3: Lightweight Pure .NET 9 Runtime ---
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Copy backend binaries and frontend assets
COPY --from=build-server /app/publish .

# Configure persistent directory for database
RUN mkdir -p /app/data

# Environment configuration
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://0.0.0.0:10000 \
    PORT=10000 \
    USE_SQLITE=true \
    SQLITE_PATH=/app/data/clienthunter.db

EXPOSE 10000

ENTRYPOINT ["dotnet", "AiClientHunter.Api.dll"]
