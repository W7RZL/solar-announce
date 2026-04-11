# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/SolarAnnounce/SolarAnnounce.csproj ./SolarAnnounce/
RUN dotnet restore SolarAnnounce/SolarAnnounce.csproj
COPY src/SolarAnnounce/ ./SolarAnnounce/
RUN dotnet publish SolarAnnounce/SolarAnnounce.csproj -c Release -o /app

# Stage 2: Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

# ScottPlot renders via SkiaSharp, which looks up fonts through fontconfig
# at runtime. The aspnet base image ships with no fonts — without this
# package the chart would still render bars but axis labels, legend text,
# and the title would all silently come out blank. fonts-dejavu-core adds
# ~2 MB and covers every glyph the chart needs.
RUN apt-get update && apt-get install -y --no-install-recommends \
    fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app .

ENV ASPNETCORE_URLS=http://+:8117
EXPOSE 8117/tcp
ENTRYPOINT ["dotnet", "SolarAnnounce.dll"]
