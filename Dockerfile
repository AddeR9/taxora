# Taxora: serve React and .NET API from the same origin on Railway.
FROM node:22-bookworm-slim AS frontend
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY index.html vite.config.ts tsconfig*.json ./
COPY src ./src
COPY public ./public
COPY scripts/generate-pwa-icons.mjs ./scripts/generate-pwa-icons.mjs
RUN VITE_TAXORA_STAGING_PREVIEW=false npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY api/Taxora.Api/Taxora.Api.csproj api/Taxora.Api/
COPY api/Taxora.Domain/Taxora.Domain.csproj api/Taxora.Domain/
COPY api/Taxora.Application/Taxora.Application.csproj api/Taxora.Application/
COPY api/Taxora.Infrastructure/Taxora.Infrastructure.csproj api/Taxora.Infrastructure/
RUN dotnet restore api/Taxora.Api/Taxora.Api.csproj
COPY api/Taxora.Api/ api/Taxora.Api/
COPY api/Taxora.Domain/ api/Taxora.Domain/
COPY api/Taxora.Application/ api/Taxora.Application/
COPY api/Taxora.Infrastructure/ api/Taxora.Infrastructure/
RUN dotnet publish api/Taxora.Api/Taxora.Api.csproj -c Release -o /publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# Npgsql's GSSAPI support loads this OS library on Railway Linux.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 poppler-utils \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=backend /publish ./
COPY --from=frontend /src/dist ./wwwroot
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
# Do not launch through sh: POSIX shells discard environment names containing
# UUID hyphens, including Admin__Accounts__<uuid>__Role and enrollment secrets.
ENV ASPNETCORE_HTTP_PORTS=8080
CMD ["dotnet", "Taxora.Api.dll"]
