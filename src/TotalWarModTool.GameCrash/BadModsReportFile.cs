using System.Globalization;
using System.Text;
using TotalWarModTool.PackFiles;

namespace TotalWarModTool.GameCrash;

public enum ReportReadStatus { Missing, Unreadable, TooLarge, NotAReport, Ok }

/// <summary>Report and Fingerprint are set for Ok; Fingerprint also for TooLarge and NotAReport. Detail is short technical English for the log, null for Ok and Missing.</summary>
public sealed record ReportReadResult(ReportReadStatus Status, BadModsReport? Report, FileFingerprint? Fingerprint, string? Detail);

public static class BadModsReportFile
{
    public const int MaxBytes = 64 * 1024;

    private const int Attempts = 3;
    private const int PauseMilliseconds = 50;

    /// <summary>Reads the report without changing it; shares the file for reading, writing and deleting. Never throws for file problems.</summary>
    public static ReportReadResult Read(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // One byte more than allowed, so that a file over the limit is seen without reading all of it.
        var buffer = new byte[MaxBytes + 1];
        var detail = string.Empty;

        // A read counts when the file has the same size and time before and after it: the game may be writing the report just now.
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            if (attempt > 1)
            {
                Thread.Sleep(PauseMilliseconds);
            }

            try
            {
                var before = FileFingerprint.TryRead(path);
                int length;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                }

                if (before is not null && before == FileFingerprint.TryRead(path))
                {
                    return Interpret(buffer, length, before);
                }

                detail = "file kept changing";
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return new ReportReadResult(ReportReadStatus.Missing, null, null, null);
            }
            catch (UnauthorizedAccessException ex)
            {
                // Waiting does not change this; a folder in the place of the file ends up here too.
                return new ReportReadResult(ReportReadStatus.Unreadable, null, null, ex.Message);
            }
            catch (IOException ex)
            {
                // Mostly a lock of another program, which may be gone on the next attempt.
                detail = ex.Message;
            }
        }

        return new ReportReadResult(ReportReadStatus.Unreadable, null, null, detail);
    }

    private static ReportReadResult Interpret(byte[] buffer, int length, FileFingerprint fingerprint)
    {
        if (length > MaxBytes)
        {
            var limit = MaxBytes.ToString(CultureInfo.InvariantCulture);
            return new ReportReadResult(ReportReadStatus.TooLarge, null, fingerprint, $"the file is larger than {limit} bytes");
        }

        using var reader = new StreamReader(new MemoryStream(buffer, 0, length), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var report = BadModsReportParser.Parse(reader.ReadToEnd());
        return report is null
            ? new ReportReadResult(ReportReadStatus.NotAReport, null, fingerprint, "the file has no line of a bad mods report")
            : new ReportReadResult(ReportReadStatus.Ok, report, fingerprint, null);
    }
}
