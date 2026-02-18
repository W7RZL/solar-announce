# Stage 1: Build and install Playwright browsers
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/SolarAnnounce/SolarAnnounce.csproj ./SolarAnnounce/
RUN dotnet restore SolarAnnounce/SolarAnnounce.csproj
COPY src/SolarAnnounce/ ./SolarAnnounce/
RUN dotnet publish SolarAnnounce/SolarAnnounce.csproj -c Release -o /app

# Install Playwright browsers in the build stage (SDK available here)
RUN /app/SolarAnnounce.dll install --with-deps chromium 2>/dev/null; \
    pwsh -Command "& {/src/SolarAnnounce/bin/Release/net10.0/playwright.ps1 install --with-deps chromium}" 2>/dev/null; \
    exit 0

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

# Playwright Chromium system dependencies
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
    libasound2t64 \
    libnspr4 \
    libnss3 \
    libxshmfence1 \
    fonts-liberation \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .
COPY --from=build /root/.cache/ms-playwright /root/.cache/ms-playwright

ENV TZ=America/Los_Angeles
ENV ASPNETCORE_URLS=http://+:8117
EXPOSE 8117/tcp
ENTRYPOINT ["dotnet", "SolarAnnounce.dll"]
