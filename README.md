# Audit Log Service

A tamper-evident audit log service built with ASP.NET Core and PostgreSQL.
Events are append-only and linked by a hash chain, so changes to past records can be detected.

Status: work in progress. The project skeleton, database and first migration are in place.
The write, query and verify APIs are being added.

## Requirements

- .NET 11 SDK
- Docker (with Docker Compose)

## Run locally

1. Start PostgreSQL:

   ```
   docker compose up -d
   ```

   Check that the container is healthy:

   ```
   docker compose ps
   ```

2. Run the API (the database table is created automatically on startup):

   ```
   cd src/AuditLog.Api
   dotnet run
   ```

3. Check that it works. Use the address printed in the terminal (for example http://localhost:5052).
   Open it in a browser, or run the command below. On Windows PowerShell use `curl.exe`,
   because `curl` there is an alias that shows a security prompt.

   ```
   curl http://localhost:5052/health
   ```

   Expected response: `{"status":"ok"}`

## Configuration

The connection string is read from configuration (`ConnectionStrings:Default`).
The default in `appsettings.Development.json` matches `docker-compose.yml`.
To use another PostgreSQL, set the environment variable `ConnectionStrings__Default`.

The database user and password in `docker-compose.yml` are for local development only.

## Database

The schema is created by EF Core migrations, which are applied when the app starts.
To create a new migration you need the EF Core tool:

```
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> -o Data/Migrations
```

## Documentation

See the `docs` folder: requirements, architecture, and the AI usage log.