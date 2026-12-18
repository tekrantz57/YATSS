using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;

namespace YATSS
{
    internal static class HeatRaceReportWriter
    {

        public static string Write(HeatRaceReport report)
        {
            string reportDirectory = GetReportDirectory();
            Directory.CreateDirectory(reportDirectory);

            string fileName = RaceArchiveWriter.FileBaseName(report.Format, report.CreatedLocal) + ".html";
            string path = Path.Combine(reportDirectory, fileName);
            Write(report, path);
            return path;
        }

        internal static string GetReportDirectory() => ApplicationPaths.ReportDirectory;

        internal static void Write(HeatRaceReport report, string path)
        {
            File.WriteAllText(path, BuildHtml(report), new UTF8Encoding(false));
        }

        public static void Open(string path)
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true
            });
        }

        internal static string BuildHtml(HeatRaceReport report)
        {
            int?[] fastestByLane = GetFastestByLane(report);
            StringBuilder html = new();
            html.AppendLine("<!doctype html>");
            string category = report.Format switch { RaceFormat.CombinedDistance => "Combined Distance Results", RaceFormat.LapFinish => "Lap Finish Results", _ => "Heat Race Results" };
            string reportTitle = string.IsNullOrWhiteSpace(report.RaceName) ? category : $"{report.RaceName} - {category}";
            html.AppendLine($"<html><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(reportTitle)}</title>");
            html.AppendLine("<style>");
            html.AppendLine("body{font-family:Segoe UI,Arial,sans-serif;margin:32px;color:#202020}");
            html.AppendLine("h1{margin:0 0 6px;font-size:28px} h2{margin-top:28px;font-size:20px}");
            html.AppendLine("table{border-collapse:collapse;width:100%;margin-top:10px} th,td{border:1px solid #bbb;padding:6px 8px;text-align:right} th:first-child,td:first-child{text-align:left}");
            html.AppendLine("th{background:#efefef}.highlight{background:#fff0a8;font-weight:700}.heat-alt{background:#dfe8f2}.muted{color:#666}.total{font-weight:700}");
            html.AppendLine("</style></head><body>");
            html.AppendLine($"<h1>{WebUtility.HtmlEncode(reportTitle)}</h1>");
            html.AppendLine("<table style=\"width:auto;margin-top:8px\"><tbody>");
            AppendMetadataRow(html, "Created", report.CreatedLocal.ToString("g", CultureInfo.CurrentCulture));
            if (!string.IsNullOrWhiteSpace(report.RaceName))
            {
                AppendMetadataRow(html, "Race name", report.RaceName);
            }
            if (report.Format == RaceFormat.LapFinish)
            {
                AppendMetadataRow(html, "Lap target", report.LapTarget.ToString(CultureInfo.InvariantCulture));
                if (report.LapFinish is { } finish)
                    AppendMetadataRow(html, "Race elapsed", (finish.ElapsedMilliseconds / 1000d).ToString("0.000", CultureInfo.InvariantCulture) + " seconds");
            }
            else
            {
                AppendMetadataRow(html, "Heat length", $"{report.HeatLengthSeconds} second(s)");
                AppendMetadataRow(html, "Between heats", $"{report.BetweenHeatsSeconds} second(s)");
            }
            AppendMetadataRow(
                html,
                "Track length",
                $"{report.TrackLengthFeet.ToString("0.00", CultureInfo.CurrentCulture)} ft");
            AppendMetadataRow(html, "Racers", report.Racers.Count.ToString(CultureInfo.InvariantCulture));
            AppendMetadataRow(html, "Scheduling", report.Format == RaceFormat.LapFinish ? "Single Race" : report.Scheduling == HeatRaceScheduling.IndependentGroups ? "Independent Groups" : "Rotation Queue");
            html.AppendLine("</tbody></table>");
            if (!string.IsNullOrWhiteSpace(report.Notes))
            {
                html.AppendLine($"<p class=\"muted\">{WebUtility.HtmlEncode(report.Notes)}</p>");
            }
            AppendQualifyingResults(html, report);
            if (report.Groups.Count > 0)
            {
                html.AppendLine("<h2>Starting Groups</h2><table><thead><tr><th>Group</th><th>Starting Lane</th><th>Racer</th></tr></thead><tbody>");
                for (int group = 0; group < report.Groups.Count; group++)
                    for (int lane = 0; lane < report.Groups[group].Count; lane++)
                        if (!string.IsNullOrWhiteSpace(report.Groups[group][lane]))
                            html.AppendLine($"<tr><td>{group + 1}</td><td>{WebUtility.HtmlEncode(report.LaneNames[lane])}</td><td>{WebUtility.HtmlEncode(report.Groups[group][lane])}</td></tr>");
                html.AppendLine("</tbody></table>");
            }
            AppendDistanceResults(html, report);
            AppendFinishOrder(html, report);
            AppendFastLaps(html, report, fastestByLane);
            AppendHeatDetails(html, report);
            AppendManualAdjustments(html, report);
            AppendReruns(html, report);
            html.AppendLine("</body></html>");
            return html.ToString();
        }

        private static void AppendMetadataRow(StringBuilder html, string label, string value)
        {
            html.AppendLine("<tr>");
            html.AppendLine($"<th>{WebUtility.HtmlEncode(label)}</th>");
            html.AppendLine($"<td>{WebUtility.HtmlEncode(value)}</td>");
            html.AppendLine("</tr>");
        }

        private static void AppendDistanceResults(StringBuilder html, HeatRaceReport report)
        {
            if (report.Format != RaceFormat.CombinedDistance) return;
            html.AppendLine("<h2>Official Combined Distance</h2><table><thead><tr><th>Place</th><th>Racer</th><th>Group</th><th>Qualifying Credit</th><th>Race Distance</th><th>Combined Distance</th><th>Director Tie Order</th></tr></thead><tbody>");
            for (int index = 0; index < report.DistanceStandings.Count; index++)
            {
                DistanceStanding row = report.DistanceStandings[index];
                html.AppendLine($"<tr><td>{index + 1}</td><td>{WebUtility.HtmlEncode(row.RacerName)}</td><td>{row.Group}</td><td>{DistanceScoring.Format(row.QualifyingHundredths)}</td><td>{DistanceScoring.Format(row.RaceLaps * 100L + (row.FinalPartialHundredths ?? 0))}</td><td class=\"total\">{DistanceScoring.Format(row.CombinedHundredths)}</td><td>{row.DirectorTieOrder + 1}</td></tr>");
            }
            html.AppendLine("</tbody></table><h2>Distance Confirmations</h2><table><thead><tr><th>Stage</th><th>Racer</th><th>Completed Laps</th><th>Estimated Fraction</th><th>Approved Fraction</th><th>Recorded</th><th>Reason</th></tr></thead><tbody>");
            foreach (QualifyingResult qualifier in report.QualifyingResults)
            {
                AppendApproval("Qualifying", qualifier.RacerName, qualifier.Distance!);
                if (report.FinalDistanceApprovals.TryGetValue(qualifier.OriginalOrder, out DistanceApproval? final))
                    AppendApproval("Race", qualifier.RacerName, final);
            }
            html.AppendLine("</tbody></table>");
            void AppendApproval(string stage, string name, DistanceApproval approval)
            {
                html.AppendLine($"<tr><td>{stage}</td><td>{WebUtility.HtmlEncode(name)}</td><td>{approval.CompletedLaps}</td><td>{(approval.EstimatedPartialHundredths.HasValue ? DistanceScoring.Format(approval.EstimatedPartialHundredths.Value) : "Unknown")}</td><td>{DistanceScoring.Format(approval.ApprovedPartialHundredths)}</td><td>{WebUtility.HtmlEncode(approval.RecordedAt.ToString("g"))}</td><td>{WebUtility.HtmlEncode(approval.Reason)}</td></tr>");
            }
        }

        private static void AppendFinishOrder(StringBuilder html, HeatRaceReport report)
        {
            if (report.Format == RaceFormat.LapFinish)
            {
                html.AppendLine("<h2>Finish Order</h2><table><thead><tr><th>Place</th><th>Racer</th><th>Lane</th><th>Completed Laps</th><th>Last Counted Crossing (seconds)</th><th>Winner</th></tr></thead><tbody>");
                foreach (var row in report.LapFinishStandings)
                    html.AppendLine($"<tr><td>{row.Place}</td><td>{WebUtility.HtmlEncode(row.RacerName)}</td><td>{WebUtility.HtmlEncode(report.LaneNames[row.LaneIndex])}</td><td>{row.CompletedLaps}</td><td>{(row.LastCrossingElapsedMilliseconds / 1000d)?.ToString("0.000", CultureInfo.InvariantCulture)}</td><td>{(row.Winner ? "Yes" : "")}</td></tr>");
                html.AppendLine("</tbody></table>");
                return;
            }
            html.AppendLine(report.Format == RaceFormat.CombinedDistance ? "<h2>Race Lap Breakdown</h2>" : "<h2>Finish Order</h2>");
            html.AppendLine($"<table><thead><tr><th>Place</th><th>Racer</th><th>{(report.Format == RaceFormat.CombinedDistance ? "Race Completed Laps" : "Total Laps")}</th>");
            for (int heat = 1; heat <= report.TotalHeats; heat++)
            {
                html.AppendLine($"<th>Heat {heat}</th>");
            }

            html.AppendLine("</tr></thead><tbody>");
            for (int i = 0; i < report.Racers.Count; i++)
            {
                HeatRaceRacerReport racer = report.Racers[i];
                html.AppendLine("<tr>");
                html.AppendLine($"<td>{i + 1}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(racer.RacerName)}</td>");
                html.AppendLine($"<td class=\"total\">{racer.TotalLaps}</td>");
                foreach (int heatLaps in racer.HeatLaps)
                {
                    html.AppendLine($"<td>{FormatCount(heatLaps)}</td>");
                }

                html.AppendLine("</tr>");
            }

            html.AppendLine("</tbody></table>");
        }

        private static void AppendQualifyingResults(StringBuilder html, HeatRaceReport report)
        {
            if (report.QualifyingResults.Count == 0)
            {
                return;
            }

            html.AppendLine("<h2>Qualifying</h2>");
            html.AppendLine("<table><thead><tr><th>Position</th><th>Racer</th><th>Lane</th><th>Session</th><th>Laps</th><th>Best Lap</th><th>Lap History</th></tr></thead><tbody>");
            for (int i = 0; i < report.QualifyingResults.Count; i++)
            {
                QualifyingResult result = report.QualifyingResults[i];
                string laneName = result.LaneIndex >= 0 && result.LaneIndex < report.LaneNames.Count
                    ? report.LaneNames[result.LaneIndex]
                    : string.Empty;
                string laneStyle = GetLaneCellStyle(report, result.LaneIndex);
                string lapHistory = result.Laps.Count == 0
                    ? "No valid laps"
                    : string.Join(", ", result.Laps.Select(lap =>
                        lap.LapMilliseconds.HasValue ? FormatLap(lap.LapMilliseconds) : "Untimed"));
                string session = result.ConfiguredDurationSeconds > 0
                    ? $"{result.ElapsedMilliseconds / 1000.0:0.0}s / {result.ConfiguredDurationSeconds}s"
                    : string.Empty;
                html.AppendLine("<tr>");
                html.AppendLine($"<td>{i + 1}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(result.RacerName)}</td>");
                html.AppendLine($"<td style=\"{laneStyle}\">{WebUtility.HtmlEncode(laneName)}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(session)}</td>");
                html.AppendLine($"<td>{result.Laps.Count}</td>");
                html.AppendLine($"<td>{(result.BestLapMilliseconds.HasValue ? FormatLap(result.BestLapMilliseconds) : "No valid lap")}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(lapHistory)}</td>");
                html.AppendLine("</tr>");
            }

            html.AppendLine("</tbody></table>");
        }

        private static void AppendManualAdjustments(StringBuilder html, HeatRaceReport report)
        {
            if (report.ManualAdjustments.Count == 0)
            {
                return;
            }

            html.AppendLine("<h2>Manual Lap Adjustments</h2>");
            html.AppendLine("<table><thead><tr><th>Heat</th><th>Lane</th><th>Racer</th><th>Change</th><th>Resulting Total</th><th>Recorded</th></tr></thead><tbody>");
            foreach (HeatRaceManualAdjustment adjustment in report.ManualAdjustments)
            {
                string change = adjustment.Delta > 0 ? $"+{adjustment.Delta}" : adjustment.Delta.ToString(CultureInfo.InvariantCulture);
                html.AppendLine("<tr>");
                html.AppendLine($"<td>{adjustment.HeatNumber}</td>");
                html.AppendLine($"<td style=\"{GetLaneCellStyle(report, adjustment.LaneIndex)}\">{WebUtility.HtmlEncode(adjustment.LaneName)}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(adjustment.RacerName)}</td>");
                html.AppendLine($"<td>{change}</td>");
                html.AppendLine($"<td>{adjustment.ResultingTotalLaps}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(adjustment.RecordedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))}</td>");
                html.AppendLine("</tr>");
            }

            html.AppendLine("</tbody></table>");
        }

        private static void AppendReruns(StringBuilder html, HeatRaceReport report)
        {
            if (report.Reruns.Count == 0) return;
            html.AppendLine("<h2>Voided Heat Attempts</h2><p>These attempts are excluded from official results.</p>");
            html.AppendLine("<table><thead><tr><th>Heat</th><th>Attempt</th><th>Recorded</th><th>Elapsed (ms)</th><th>Reason</th></tr></thead><tbody>");
            foreach (HeatRaceRerun rerun in report.Reruns)
                html.AppendLine($"<tr><td>{rerun.HeatNumber}</td><td>{rerun.DiscardedAttempt}</td><td>{WebUtility.HtmlEncode(rerun.RecordedAt.ToString("g"))}</td><td>{rerun.DiscardedElapsedMilliseconds}</td><td>{WebUtility.HtmlEncode(rerun.Reason)}</td></tr>");
            html.AppendLine("</tbody></table>");
        }

        private static void AppendHeatDetails(StringBuilder html, HeatRaceReport report)
        {
            html.AppendLine("<h2>Heat Details</h2>");
            html.AppendLine("<table><thead><tr><th>Heat</th><th>Lane</th><th>Racer</th><th>Heat Laps</th><th>Total Laps</th><th>Best Lap</th></tr></thead><tbody>");
            foreach (HeatRaceLaneResult result in report.LaneResults)
            {
                string rowClass = result.HeatNumber % 2 == 0 ? " class=\"heat-alt\"" : string.Empty;
                html.AppendLine($"<tr{rowClass}>");
                html.AppendLine($"<td>{result.HeatNumber}</td>");
                html.AppendLine($"<td style=\"{GetLaneCellStyle(report, result.LaneIndex)}\">{WebUtility.HtmlEncode(result.LaneName)}</td>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(result.RacerName)}</td>");
                html.AppendLine($"<td>{FormatCount(result.HeatLaps)}</td>");
                html.AppendLine($"<td>{FormatCount(result.TotalLaps)}</td>");
                html.AppendLine($"<td>{FormatLap(result.BestLapMilliseconds)}</td>");
                html.AppendLine("</tr>");
            }

            html.AppendLine("</tbody></table>");
        }

        private static void AppendFastLaps(StringBuilder html, HeatRaceReport report, IReadOnlyList<int?> fastestByLane)
        {
            html.AppendLine("<h2>Fast Laps By Lane</h2>");
            html.AppendLine("<table><thead><tr><th>Racer</th>");
            for (int lane = 0; lane < report.LaneNames.Count; lane++)
            {
                html.AppendLine($"<th style=\"{GetLaneCellStyle(report, lane)}\">{WebUtility.HtmlEncode(report.LaneNames[lane])}</th>");
            }

            html.AppendLine("</tr></thead><tbody>");
            foreach (HeatRaceRacerReport racer in report.Racers.OrderBy(racer => racer.RacerName, StringComparer.OrdinalIgnoreCase))
            {
                html.AppendLine("<tr>");
                html.AppendLine($"<td>{WebUtility.HtmlEncode(racer.RacerName)}</td>");
                for (int lane = 0; lane < report.LaneNames.Count; lane++)
                {
                    int? lap = lane < racer.BestLapByLaneMilliseconds.Count ? racer.BestLapByLaneMilliseconds[lane] : null;
                    bool highlight = lap.HasValue && lane < fastestByLane.Count && fastestByLane[lane] == lap;
                    string cssClass = highlight ? " class=\"highlight\"" : string.Empty;
                    html.AppendLine($"<td{cssClass}>{FormatLap(lap)}</td>");
                }

                html.AppendLine("</tr>");
            }

            html.AppendLine("</tbody></table>");
        }

        private static int?[] GetFastestByLane(HeatRaceReport report)
        {
            int?[] fastest = new int?[report.LaneNames.Count];
            foreach (HeatRaceRacerReport racer in report.Racers)
            {
                for (int lane = 0; lane < racer.BestLapByLaneMilliseconds.Count && lane < fastest.Length; lane++)
                {
                    if (racer.BestLapByLaneMilliseconds[lane] is not int lap)
                    {
                        continue;
                    }

                    fastest[lane] = !fastest[lane].HasValue
                        ? lap
                        : Math.Min(fastest[lane]!.Value, lap);
                }
            }

            return fastest;
        }

        private static string GetLaneCellStyle(HeatRaceReport report, int laneIndex)
        {
            if (laneIndex < 0 || laneIndex >= report.LaneColorArgb.Count)
            {
                return string.Empty;
            }

            Color color = Color.FromArgb(report.LaneColorArgb[laneIndex]);
            double luminance = (0.299 * color.R) + (0.587 * color.G) + (0.114 * color.B);
            string foreground = luminance >= 150 ? "#000000" : "#ffffff";
            return $"background:#{color.R:X2}{color.G:X2}{color.B:X2};color:{foreground};font-weight:700";
        }

        private static string FormatLap(int? milliseconds) =>
            milliseconds.HasValue
                ? (milliseconds.Value / 1000.0).ToString("0.000", CultureInfo.InvariantCulture)
                : string.Empty;

        private static string FormatCount(int value) =>
            value > 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }
}
