# Migrating to 5.0

5.0 moves `BAUERGROUP.Shared.Core` to **Sentry 7** (`Sentry`, `Sentry.NLog` 7.1) and **CsvHelper 34** (34.1). Both
are breaking upstream releases whose types are part of this library's public API, so they ship together in one major
version. Nothing else changed.

Upstream guides: [Sentry .NET 7.0.0 changelog](https://github.com/getsentry/sentry-dotnet/blob/7.1.0/CHANGELOG.md#700)
and [CsvHelper 33 to 34](https://github.com/JoshClose/CsvHelper/blob/v34.1.0/docs/releases/v34.0.0/migration.md).

## Error tracking (Sentry 7)

### What stays the same

- `BGLogger.Configuration.SentryDsn`, `SentryEnvironment`, `SentryMinimumEventLevel`, `SentryMinimumBreadcrumbLevel`,
  the cache settings and `ErrorTracking = true` work as before. Errors, breadcrumbs, tags, context properties and the
  offline cache behave as in 4.x.
- `BGErrorTracking.Init`, `CaptureException`, `CaptureMessage`, breadcrumbs, user, tags and transactions keep their
  signatures. They still expose Sentry types (`SentryOptions`, `SentryId`, `Scope`, `SentryLevel`), now from Sentry 7.
- Self-hosted Bugsink keeps working: checked end to end against Bugsink 2.7.3 (the image behind `bugsink/bugsink:2`)
  through the BGLogger target, `BGErrorTracking.CaptureException` and `BGErrorTracking.Warning`.

### What changed

- **Who starts the Sentry SDK.** `Sentry.NLog` 7 no longer starts the SDK. `ErrorTracking = true` now starts it
  through `BGErrorTracking` with the logger's settings (DSN, environment, `AttachStacktrace`, `SendDefaultPii`, offline
  cache), unless `BGErrorTracking.Init` or the application has already started it; the target then reports through
  that SDK and the logger's `SentryDsn`/`SentryEnvironment` do not apply. `ErrorTracking = false` stops the SDK only if
  `ErrorTracking = true` started it.
- **`BGErrorTracking.Init` takes over.** Called after `ErrorTracking = true`, it replaces the SDK the logger started
  with its own options (release, sample rates, `BeforeSend` tags, your `configureOptions`). In 4.x the last
  initialization won silently; now `Init` always wins and the logger target keeps reporting through it.
- **Invalid DSN fails fast.** `ErrorTracking = true` with a malformed `SentryDsn` throws `ArgumentException` from the
  setter and leaves error tracking off (the SDK now starts there, not inside NLog's target initialization).
- **No structured logs.** Sentry 7 sends every NLog entry from `Info` up as a Sentry structured log by default. The
  BGLogger target sets `MinimumLogLevel = Off`, as 4.x sent none (Bugsink discards them anyway).
- **Protected `TargetErrorTracking`** (for subclasses of `BGLoggerConfiguration`) is the Sentry 7 `SentryTarget`:
  `Options.Dsn`, `Options.Environment`, `Options.InitializeSdk`, `Options.AttachStacktrace`, `Options.SendDefaultPii`
  and the cache settings are gone from `SentryNLogOptions`.
- **Own Sentry code** compiled against 4.x may need the Sentry 7 changes: `SentryOptions.EnableLogs`,
  `EnableMetrics`, `ApplyDefaultTags`, `Scope.Release`/`Distribution` are removed; `Logging.AddSentry()` and the
  Serilog/log4net integrations no longer start the SDK either.

## CSV files (CsvHelper 34)

### Record types

CsvHelper 34 maps records with a source generator instead of reflection. Every type passed to
`CSVFileReader.ReadRecords<T>()`, `CSVFileWriter.WriteHeader<T>()`, `WriteRecord<T>()` or `WriteRecords<T>()` must be
declared `[CsvRecord]` and `partial`; other types throw `InvalidOperationException` at run time.

```csharp
// 4.x
public class Order { public int Id { get; set; } public string Name { get; set; } }

// 5.0
using CsvHelper;

[CsvRecord]
public partial class Order { public int Id { get; set; } public string Name { get; set; } = ""; }
```

The generator comes with `BAUERGROUP.Shared.Core` (the CsvHelper dependency is no longer `PrivateAssets` for
analyzers), so no extra package reference is needed. Mapping attributes are renamed (`[Name]` to `[CsvColumn("...")]`,
`[Ignore]` to `[CsvIgnore]`, `[Optional]` to `[CsvColumn(Optional = true)]`, ...) and the `CsvHelper.Configuration`
namespaces are gone; see the upstream guide. 34 also reads public fields and internal properties: mark those that
have no column `[CsvIgnore]`, and computed (get-only) properties are no longer written.

### CSVFileReader / CSVFileWriter

The constructors keep their parameters; encoding (UTF-16 LE by default), separator `;`, quote, comment lines (`#`),
trimming, skipping of blank and whitespace-only records and the culture work as before.

| | 4.x | 5.0 |
|---|---|---|
| `delimiter` | any string | exactly one character, otherwise `ArgumentException` |
| `quoteAllFields: false` (writer) | no field quoted, even one containing `;` | only fields that need quotes are quoted |
| `CSVFileWriter.WriteRecords(IEnumerable)` | non-generic | `WriteRecords<T>(IEnumerable<T>)`; source-compatible for typed collections |
| `WriteHeader<T>()`, `WriteRecord<T>()` | caller ends the line with `NextRecord()` | end the line themselves; a following `NextRecord()` does nothing, so 4.x code keeps working |
| `NextRecord()` after `WriteField` | ends the record | unchanged |
| `DateTime` fields when writing | culture format (`G`) | ISO 8601 (`O`) unless the record type sets `[CsvFormat]` |
| Header names when reading | exact match | exact first, then ignoring case and surrounding whitespace |
| Bad quoting / missing fields when reading | throw | recovered (bad quoting) and `""` (missing field) |
| `quoteAllFields` (reader) | no effect | no effect |
| Written data | at each `NextRecord()` | buffered, written on `Dispose()`/`Close()` at the latest |
