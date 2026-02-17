using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

Log.Information("SolarAnnounce starting...");
Log.Information("SolarAnnounce placeholder. Services will be wired in subsequent tasks.");
