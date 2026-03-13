# Solar Announce

A Dockerized ASP.NET Core Web API that monitors my residential Tigo Energy solar system. When triggered via HTTP (typically by a Home Assistant automation at sunset), it scrapes production data from the Tigo web portal and optionally emails a daily report with a chart screenshot.

## Configuration

All configuration is via environment variables. Copy `.env.example` to `.env` and fill in real values. 

| Variable | Required | Description |
|----------|----------|-------------|
| `TIGO_PORTAL_URL` | Yes | Public share URL for your Tigo system's charts page |
| `SMTP_HOST` | Yes | SMTP server hostname |
| `SMTP_PORT` | No | SMTP port (default: 587) |
| `SMTP_USER` | Yes | SMTP username |
| `SMTP_PASSWORD` | Yes | SMTP password / app-specific password |
| `EMAIL_FROM` | Yes | Sender email address |
| `EMAIL_RECIPIENTS` | Yes | Comma-separated recipient email addresses |
