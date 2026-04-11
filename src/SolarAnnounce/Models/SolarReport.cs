namespace SolarAnnounce.Models;

public record SolarReport(string DailyEnergy, DateOnly ReportDate, byte[]? ChartPng);
