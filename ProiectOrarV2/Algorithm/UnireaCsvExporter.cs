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
    /// <b>A blocked hour is printed only if it asks to be.</b> Whether it appears is the block's own
    /// business (<see cref="BlockedHourDisplay"/>), not this format's: a <c>NoShow</c> block reads as
    /// an empty cell here exactly as it does in the workbook, and a <c>Show</c> block prints its
    /// reason in both. This class used to force every block to read as empty, which was the right
    /// answer while a block had no say — and is still what the default <c>NoShow</c> gives.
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

        /// <summary>
        /// One CSV per Unirea sheet, in the workbook's sheet order. <b>File names lead with the day
        /// number</b> (<c>1_Elevi_Luni.csv</c>) even though the worksheet names no longer do: a
        /// workbook keeps its tabs in the order they were added, but a folder or a zip listing is read
        /// in name order, and <c>Luni</c>-to-<c>Vineri</c> do not sort chronologically. The two series
        /// are numbered independently, so a listing reads <c>1_Elevi_Luni, 1_Profesori_Luni,
        /// 2_Elevi_Marti</c> and so on, by weekday, with a day's two files together.
        /// </summary>
        public IReadOnlyList<UnireaCsvFile> BuildFiles(Schedule schedule, List<Class> classes)
        {
            return new UnireaScheduleLayout(_settings)
                .Build(schedule, classes)
                .Select(sheet => new UnireaCsvFile($"{sheet.DayNumber}_{sheet.Name}.csv", ToCsv(sheet)))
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
