# syntax=docker/dockerfile:1.7
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src

COPY global.json dotnet-tools.json ./
COPY src/DiveHub.Domain/DiveHub.Domain.csproj src/DiveHub.Domain/
COPY src/DiveHub.Application/DiveHub.Application.csproj src/DiveHub.Application/
COPY src/DiveHub.Infrastructure/DiveHub.Infrastructure.csproj src/DiveHub.Infrastructure/
COPY src/DiveHub.Api/DiveHub.Api.csproj src/DiveHub.Api/
COPY src/DiveHub.Web/DiveHub.Web.csproj src/DiveHub.Web/
RUN dotnet restore src/DiveHub.Api/DiveHub.Api.csproj \
    && dotnet restore src/DiveHub.Web/DiveHub.Web.csproj

COPY src/ src/
RUN dotnet publish src/DiveHub.Api/DiveHub.Api.csproj \
      --no-restore -c Release -o /out/api -p:UseAppHost=false \
    && dotnet publish src/DiveHub.Web/DiveHub.Web.csproj \
      --no-restore -c Release -o /out/web -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080

FROM runtime AS api
COPY --from=build /out/api/ ./
RUN mkdir -p /var/lib/divehub/media /var/lib/divehub/api-keys \
    && chown -R "$APP_UID" /app /var/lib/divehub
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD curl --fail --silent --show-error http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "DiveHub.Api.dll"]

FROM runtime AS web
COPY --from=build /out/web/ ./
RUN mkdir -p /var/lib/divehub/web-keys \
    && chown -R "$APP_UID" /app /var/lib/divehub
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD curl --fail --silent --show-error http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "DiveHub.Web.dll"]
