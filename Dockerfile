# ── Build stage ───────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce sadece .csproj kopyala — bağımlılık restore katmanı cache'lenir
COPY DroneKurye.csproj ./
RUN dotnet restore

# Kaynak kodun geri kalanını kopyala ve Release olarak publish et
COPY . ./
RUN dotnet publish DroneKurye.csproj -c Release -o /app/publish --no-restore

# ── Runtime stage ─────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*

# SQLite DB için kalıcı veri klasörü (volume mount noktası)
RUN mkdir -p /app/data

# Publish çıktısını kopyala (wwwroot ve models dahil)
COPY --from=build /app/publish .

# Ortam değişkenleri
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ConnectionStrings__Default="Data Source=/app/data/dronekurye.db"

EXPOSE 8080

ENTRYPOINT ["dotnet", "DroneKurye.dll"]
