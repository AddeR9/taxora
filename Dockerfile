# Taxora: serve React and .NET API from the same origin on Railway.
FROM node:22-bookworm-slim AS frontend
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY index.html vite.config.ts tsconfig*.json ./
COPY src ./src
COPY public ./public
COPY scripts/generate-pwa-icons.mjs ./scripts/generate-pwa-icons.mjs
RUN VITE_TAXORA_LEDGER_DEMO=true npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY api/Taxora.Api/Taxora.Api.csproj api/Taxora.Api/
RUN dotnet restore api/Taxora.Api/Taxora.Api.csproj
COPY api/Taxora.Api/ api/Taxora.Api/
RUN dotnet publish api/Taxora.Api/Taxora.Api.csproj -c Release -o /publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Npgsql's GSSAPI support loads this OS library on Railway Linux.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=backend /publish ./
COPY --from=frontend /src/dist ./wwwroot
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
CMD ["sh", "-c", "exec dotnet Taxora.Api.dll --urls http://0.0.0.0:${PORT:-8080}"]
