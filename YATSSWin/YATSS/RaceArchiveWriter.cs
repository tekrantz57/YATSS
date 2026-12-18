using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YATSS
{
    public sealed record RaceArchive(
        int SchemaVersion,
        string ApplicationVersion,
        DateTimeOffset ExportedAt,
        HeatRaceReport Race);

    public sealed record RaceExportOptions(
        bool ExportJson = true,
        bool ExportCsv = true);

    public sealed record RaceExportPlan(Guid EventId, DateTimeOffset CreatedAt,
        string OutputDirectory, RaceExportOptions Options);

    public sealed record RaceExportPaths(
        string Html,
        string? Json,
        string? ResultsCsv,
        string? LapsCsv,
        string? QualifyingCsv,
        string? AdjustmentsCsv);

    public static class RaceArchiveWriter
    {
        public const int CurrentSchemaVersion = 5;
        internal static string FileBaseName(RaceFormat format, DateTime createdLocal, Guid? eventId = null) =>
            $"{(format switch { RaceFormat.CombinedDistance => "CombinedDistance", RaceFormat.LapFinish => "LapFinish", _ => "HeatRace" })}_{createdLocal:yyyyMMdd_HHmmss}" +
            (eventId.HasValue ? $"_{eventId.Value:N}" : "");

        public static RaceExportPaths Write(
            HeatRaceReport report,
            string? outputDirectory = null,
            RaceExportOptions? exportOptions = null,
            RaceExportPlan? exportPlan = null) => WriteCore(report, outputDirectory, exportOptions, exportPlan, null);

        internal static RaceExportPaths WriteCore(HeatRaceReport report, string? outputDirectory,
            RaceExportOptions? exportOptions, RaceExportPlan? exportPlan, Action<int>? published)
        {
            if (exportPlan != null)
            {
                if (exportPlan.EventId == Guid.Empty || exportPlan.Options == null ||
                    !Path.IsPathFullyQualified(exportPlan.OutputDirectory))
                    throw new ArgumentException("Invalid saved race export plan.");
                outputDirectory = exportPlan.OutputDirectory;
                exportOptions = exportPlan.Options;
                report = report with { CreatedLocal = exportPlan.CreatedAt.DateTime };
            }
            RaceExportOptions options = exportOptions ?? new RaceExportOptions();
            string directory = string.IsNullOrWhiteSpace(outputDirectory)
                ? HeatRaceReportWriter.GetReportDirectory()
                : Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(directory);

            string baseName = FileBaseName(report.Format, report.CreatedLocal, exportPlan?.EventId);
            RaceExportPaths paths = new(
                Path.Combine(directory, $"{baseName}.html"),
                options.ExportJson ? Path.Combine(directory, $"{baseName}.json") : null,
                options.ExportCsv ? Path.Combine(directory, $"{baseName}_results.csv") : null,
                options.ExportCsv ? Path.Combine(directory, $"{baseName}_laps.csv") : null,
                options.ExportCsv ? Path.Combine(directory, $"{baseName}_qualifying.csv") : null,
                options.ExportCsv ? Path.Combine(directory, $"{baseName}_adjustments.csv") : null);

            List<(string Path, Func<string> Render)> artifacts = new()
            {
                (paths.Html, () => HeatRaceReportWriter.BuildHtml(report))
            };
            if (paths.Json != null)
            {
                artifacts.Add((paths.Json, () => BuildJson(report, exportPlan?.CreatedAt ?? DateTimeOffset.Now)));
            }

            if (paths.ResultsCsv != null && paths.LapsCsv != null &&
                paths.QualifyingCsv != null && paths.AdjustmentsCsv != null)
            {
                artifacts.Add((paths.ResultsCsv, () => BuildResultsCsv(report)));
                artifacts.Add((paths.LapsCsv, () => BuildLapsCsv(report)));
                artifacts.Add((paths.QualifyingCsv, () => BuildQualifyingCsv(report)));
                artifacts.Add((paths.AdjustmentsCsv, () => BuildAdjustmentsCsv(report)));
                if (report.Reruns.Count > 0)
                    artifacts.Add((Path.Combine(directory, $"{baseName}_reruns.csv"), () => BuildRerunsCsv(report)));
                if (report.Format == RaceFormat.CombinedDistance)
                {
                    artifacts.Add((Path.Combine(directory, $"{baseName}_distance.csv"), () => BuildDistanceCsv(report)));
                    artifacts.Add((Path.Combine(directory, $"{baseName}_distance_confirmations.csv"), () => BuildDistanceConfirmationsCsv(report)));
                }
            }
            AtomicRaceExports.Write(artifacts, exportPlan,
                exportPlan == null ? null : Path.Combine(directory, baseName + ".yatss-export"), published);
            return paths;
        }

        private static string BuildJson(HeatRaceReport report, DateTimeOffset exportedAt)
        {
            string applicationVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
            RaceArchive archive = new(
                CurrentSchemaVersion,
                applicationVersion,
                exportedAt,
                report);
            JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
            {
                WriteIndented = true
            };
            options.Converters.Add(new JsonStringEnumConverter());
            return JsonSerializer.Serialize(archive, options);
        }

        private static string BuildRerunsCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv, "Heat", "DiscardedAttempt", "RecordedAt", "ElapsedMilliseconds", "Reason",
                "VoidedLaneResultsJson", "VoidedLapsJson", "VoidedAdjustmentsJson", "VoidedDistanceApprovalsJson");
            foreach (HeatRaceRerun rerun in report.Reruns)
                AppendRow(csv, rerun.HeatNumber, rerun.DiscardedAttempt, rerun.RecordedAt.ToString("O"),
                    rerun.DiscardedElapsedMilliseconds, rerun.Reason, JsonSerializer.Serialize(rerun.LaneResults),
                    JsonSerializer.Serialize(rerun.Laps), JsonSerializer.Serialize(rerun.ManualAdjustments),
                    JsonSerializer.Serialize(rerun.FinalDistanceApprovals));
            return csv.ToString();
        }

        private static string BuildResultsCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv,
                "RaceName", "CreatedLocal", "FinalPlace", "Heat", "LaneNumber", "LaneName",
                "Racer", "HeatLaps", "TotalLaps", "BestLapMilliseconds", "Scheduling", "Group", "HeatLengthSeconds",
                "RaceFormat", "LapTarget", "RaceElapsedMilliseconds", "LastCrossingElapsedMilliseconds", "Winner");
            Dictionary<string, int> places = report.Racers
                .Select((racer, index) => new { racer.RacerName, Place = index + 1 })
                .ToDictionary(item => item.RacerName, item => item.Place, StringComparer.OrdinalIgnoreCase);
            if (report.Format == RaceFormat.LapFinish)
                places = report.LapFinishStandings.ToDictionary(row => row.RacerName, row => row.Place, StringComparer.OrdinalIgnoreCase);
            foreach (HeatRaceLaneResult result in report.LaneResults)
            {
                var finishRow = report.LapFinishStandings.FirstOrDefault(row => row.LaneIndex == result.LaneIndex);
                AppendRow(csv,
                    report.RaceName,
                    report.CreatedLocal.ToString("O", CultureInfo.InvariantCulture),
                    places.GetValueOrDefault(result.RacerName),
                    result.HeatNumber,
                    result.LaneIndex + 1,
                    result.LaneName,
                    result.RacerName,
                    result.HeatLaps,
                    result.TotalLaps,
                    result.BestLapMilliseconds,
                    report.Scheduling,
                    report.Scheduling == HeatRaceScheduling.IndependentGroups ? (result.HeatNumber - 1) / report.LaneNames.Count + 1 : 1,
                    report.Format == RaceFormat.LapFinish ? null : report.HeatLengthSeconds,
                    report.Format, report.Format == RaceFormat.LapFinish ? report.LapTarget : null,
                    report.LapFinish?.ElapsedMilliseconds, finishRow?.LastCrossingElapsedMilliseconds, finishRow?.Winner);
            }

            return csv.ToString();
        }

        private static string BuildDistanceCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv, "RaceName", "Position", "RacerId", "Racer", "Group", "QualifyingHundredths", "RaceLaps", "FinalPartialHundredths", "CombinedHundredths", "BestLapMilliseconds", "DirectorTieOrder");
            for (int index = 0; index < report.DistanceStandings.Count; index++)
            {
                DistanceStanding row = report.DistanceStandings[index];
                AppendRow(csv, report.RaceName, index + 1, row.RacerId, row.RacerName, row.Group,
                    row.QualifyingHundredths, row.RaceLaps, row.FinalPartialHundredths, row.CombinedHundredths, row.BestLapMilliseconds, row.DirectorTieOrder + 1);
            }
            return csv.ToString();
        }

        private static string BuildDistanceConfirmationsCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv, "RaceName", "RacerId", "Racer", "Stage", "CompletedLaps", "EstimatedPartialHundredths", "ApprovedPartialHundredths", "RecordedAt", "Reason");
            foreach (QualifyingResult qualifier in report.QualifyingResults)
            {
                AppendApproval("Qualifying", qualifier, qualifier.Distance!);
                if (report.FinalDistanceApprovals.TryGetValue(qualifier.OriginalOrder, out DistanceApproval? final)) AppendApproval("Race", qualifier, final);
            }
            return csv.ToString();
            void AppendApproval(string stage, QualifyingResult qualifier, DistanceApproval approval) =>
                AppendRow(csv, report.RaceName, qualifier.OriginalOrder, qualifier.RacerName, stage, approval.CompletedLaps,
                    approval.EstimatedPartialHundredths, approval.ApprovedPartialHundredths, approval.RecordedAt.ToString("O"), approval.Reason);
        }

        private static string BuildLapsCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv,
                "RaceName", "Heat", "LaneNumber", "LaneName", "Racer", "LapNumberInHeat",
                "RacerTotalLapNumber", "LapMilliseconds", "RaceElapsedMilliseconds", "FastestLapEligible");
            foreach (HeatRaceLapRecord lap in report.Laps)
            {
                AppendRow(csv,
                    report.RaceName,
                    lap.HeatNumber,
                    lap.LaneIndex + 1,
                    lap.LaneName,
                    lap.RacerName,
                    lap.LapNumberInHeat,
                    lap.RacerTotalLapNumber,
                    lap.LapMilliseconds,
                    lap.RaceElapsedMilliseconds,
                    lap.FastestLapEligible);
            }

            return csv.ToString();
        }

        private static string BuildQualifyingCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv,
                "RaceName", "Position", "OriginalOrder", "LaneNumber", "LaneName", "Racer",
                "ConfiguredDurationSeconds", "ElapsedMilliseconds", "LapNumber", "LapMilliseconds",
                "SessionElapsedMilliseconds", "IsBestLap");
            for (int position = 0; position < report.QualifyingResults.Count; position++)
            {
                QualifyingResult result = report.QualifyingResults[position];
                string laneName = result.LaneIndex >= 0 && result.LaneIndex < report.LaneNames.Count
                    ? report.LaneNames[result.LaneIndex]
                    : string.Empty;
                if (result.Laps.Count == 0)
                {
                    AppendRow(csv,
                        report.RaceName,
                        position + 1,
                        result.OriginalOrder + 1,
                        result.LaneIndex >= 0 ? result.LaneIndex + 1 : null,
                        laneName,
                        result.RacerName,
                        result.ConfiguredDurationSeconds,
                        result.ElapsedMilliseconds,
                        null,
                        null,
                        null,
                        false);
                    continue;
                }

                foreach (QualifyingLapRecord lap in result.Laps)
                {
                    AppendRow(csv,
                        report.RaceName,
                        position + 1,
                        result.OriginalOrder + 1,
                        result.LaneIndex + 1,
                        laneName,
                        result.RacerName,
                        result.ConfiguredDurationSeconds,
                        result.ElapsedMilliseconds,
                        lap.LapNumber,
                        lap.LapMilliseconds,
                        lap.SessionElapsedMilliseconds,
                        lap.LapMilliseconds.HasValue && result.BestLapMilliseconds == lap.LapMilliseconds);
                }
            }

            return csv.ToString();
        }

        private static string BuildAdjustmentsCsv(HeatRaceReport report)
        {
            StringBuilder csv = new();
            AppendRow(csv,
                "RaceName", "Heat", "LaneNumber", "LaneName", "Racer", "Delta",
                "ResultingTotalLaps", "RaceElapsedMilliseconds", "RecordedAt");
            foreach (HeatRaceManualAdjustment adjustment in report.ManualAdjustments)
            {
                AppendRow(csv,
                    report.RaceName,
                    adjustment.HeatNumber,
                    adjustment.LaneIndex + 1,
                    adjustment.LaneName,
                    adjustment.RacerName,
                    adjustment.Delta,
                    adjustment.ResultingTotalLaps,
                    adjustment.RaceElapsedMilliseconds,
                    adjustment.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
            }

            return csv.ToString();
        }

        private static void AppendRow(StringBuilder csv, params object?[] values)
        {
            csv.AppendLine(string.Join(",", values.Select(FormatCsvValue)));
        }

        private static string FormatCsvValue(object? value)
        {
            string text = value switch
            {
                null => string.Empty,
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
                _ => value.ToString() ?? string.Empty
            };
            return text.IndexOfAny([',', '"', '\r', '\n']) >= 0
                ? $"\"{text.Replace("\"", "\"\"")}\""
                : text;
        }
    }
}
