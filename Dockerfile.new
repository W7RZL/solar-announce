# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/SolarAnnounce/SolarAnnounce.csproj ./SolarAnnounce/
RUN dotnet restore SolarAnnounce/SolarAnnounce.csproj
COPY src/SolarAnnounce/ ./SolarAnnounce/
RUN dotnet publish SolarAnnounce/SolarAnnounce.csproj -c Release -o /app

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app

# Playwright requires these system dependencies for Chromium
RUN apt-get update && apt-get install -y --no-install-recommends \
    libatk1.0-0 \
    libatk-bridge2.0-0 \
    libcups2 \
    libdrm2 \
    libxkbcommon0 \
    libxcomposite1 \
    libxdamage1 \
    libxfixes3 \
    libxrandr2 \
    libgbm1 \
    libpango-1.0-0 \
    libcairo2 \
    libasound2 \
    libnspr4 \
    libnss3 \
    libxshmfence1 \
    fonts-liberation \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .

# Install Playwright Chromium browser
RUN dotnet tool install --global Microsoft.Playwright.CLI || true
ENV PATH="${PATH}:/root/.dotnet/tools"
RUN playwright install --with-deps chromium || true

ENV TZ=America/Los_Angeles
ENTRYPOINT ["dotnet", "SolarAnnounce.dll"]
