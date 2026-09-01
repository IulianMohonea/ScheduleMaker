using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>One laid-out sheet as CSV text, named after the worksheet it stands for.</summary>
    public sealed record UnireaCsvFile(string FileName, string Content);

    /// <summary>
    /// Exports a schedule in the "Orar Unirea" layout as CSV — the same ten sheets
    /// <see cref="UnireaScheduleExporter"/> writes, from the same <see cref="UnireaScheduleLayout"/>,
    /// with the styling dropped. CSV has no notion of sheets, so each one becomes its own file and
    /// <see cref="BuildZip"/> bundles them into a single download.
    /// </summary>
    /// <remarks>
    /// <b>Blocked hours export as empty cells.</b> The workbook marks them with an <c>X</c> and
    /// explains each one under the grid; here a blocked hour reads exactly like a free one, and the
    /// <c>Blocat:</c> notes are left out with it. A blocked hour is a catalog fact about what may not
    /// be scheduled, and this file is the schedule — a consumer parsing these columns wants "nothing
    /// is taught then", which is what an empty cell already says.
    /// </remarks>
    public class UnireaCsvExporter
    {
        // Excel opens a BOM-less UTF-8 CSV in the system codepage, which mangles the diacritics in
        // Romanian teacher names (ȘTEFĂNESCU → ?TEF?NESCU). The BOM is what makes it read as UTF-8.
        // Encoding.GetBytes never emits the preamble by itself, so it is written explicitly below.
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true);

        private readonly SchoolSettings _settings;

        public UnireaCsvExporter()
            : this(RuntimeSchoolSettings.Current)
        {
        }

        /// <param name="settings">
        /// The settings the schedule was built with (period-to-clock-hour mapping, export language).
        /// </param>
        public UnireaCsvExporter(SchoolSettings settings)
        {
            _settings = settings;
        }

        /// <summary>A timestamped name for the bundle, matching the workbook's <c>Orar_Unirea_*</c>.</summary>
        public static string SuggestedZipFileName() =>
            $"Orar_Unirea_{DateTime.Now:yyyyMMdd_HHmmss}.zip";

        /// <summary>One CSV per Unirea sheet, in the workbook's sheet order.</summary>
        public IReadOnlyList<UnireaCsvFile> BuildFiles(Schedule schedule, List<Class> classes)
        {
            return new UnireaScheduleLayout(_settings, markBlockedHours: false)
                .Build(schedule, classes)
                .Select(sheet => new UnireaCsvFile($"{sheet.Name}.csv", ToCsv(sheet)))
                .ToList();
        }

        /// <summary>The same files as a zip archive, ready to be handed to a browser.</summary>
        public byte[] BuildZip(Schedule schedule, List<Class> classes)
        {
            var files = BuildFiles(schedule, classes);

            using var buffer = new MemoryStream();
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in files)
                {
                    var entry = archive.CreateEntry(file.FileName, CompressionLevel.Optimal);
                    using var writer = new StreamWriter(entry.Open(), Utf8);
                    writer.Write(file.Content);
                }
            }

            return buffer.ToArray();
        }

        /// <summary>
        /// One CSV line per layout row. Every row is padded to the sheet's width, so each line
        /// carries the same field count — the merged title and note rows included, which is what
        /// keeps the file a rectangle a CSV reader can take.
        /// </summary>
        private static string ToCsv(UnireaLayoutSheet sheet)
        {
            var builder = new StringBuilder();

            foreach (var row in sheet.Rows)
            {
                builder.Append(string.Join(",", row.Cells.Select(Escape)));
                builder.Append("\r\n");
            }

            return builder.ToString();
        }

        /// <summary>RFC 4180 quoting: only where a field needs it, quotes doubled inside.</summary>
        private static string Escape(string value)
        {
            if (value.Length == 0)
            {
                return string.Empty;
            }

            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
            {
                return value;
            }

            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
    }
}
