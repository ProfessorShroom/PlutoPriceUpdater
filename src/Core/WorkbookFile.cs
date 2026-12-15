using OfficeOpenXml;
using System;
using System.IO;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    internal static class WorkbookFile
    {
        private static readonly object FileLock = new();

        public static bool IsOds(string path) =>
            string.Equals(Path.GetExtension(path), ".ods", StringComparison.OrdinalIgnoreCase);

        public static byte[] ReadBytes(string path)
        {
            lock (FileLock)
                return File.ReadAllBytes(path);
        }

        public static T Read<T>(string path, Func<ISheet, T> read)
        {
            byte[] bytes = ReadBytes(path);
            if (IsOds(path))
                return read(OdsWorkbook.Load(bytes).FirstSheet);

            using var pkg = new ExcelPackage(new MemoryStream(bytes));
            return read(new EpplusSheet(pkg.Workbook.Worksheets[0]));
        }

        public static T Edit<T>(string path, Func<ISheet, CollectionReader.HeaderInfo, T> change)
        {
            lock (FileLock)
            {
                EnsureNotOpenElsewhere(path);

                bool isOds = IsOds(path);
                string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + (isOds ? ".ods" : ".xlsx"));
                File.Copy(path, temp, true);

                try
                {
                    using var pkg = isOds ? null : new ExcelPackage(new FileInfo(temp));
                    var ods = isOds ? OdsWorkbook.Load(temp) : null;
                    ISheet ws = isOds ? ods!.FirstSheet : new EpplusSheet(pkg!.Workbook.Worksheets[0]);

                    var header = CollectionReader.FindHeader(ws)
                        ?? throw new InvalidDataException("Could not find the column headers in the spreadsheet.");

                    T result = change(ws, header);

                    if (ods != null)
                    {
                        ods.Save(temp);
                    }
                    else
                    {
                        XlsxFormulas.Recalculate(pkg!);
                        pkg!.Save();
                    }
                    File.Copy(temp, path, true);
                    return result;
                }
                finally
                {
                    try { File.Delete(temp); } catch { }
                }
            }
        }

        public static void EnsureNotOpenElsewhere(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            string name = Path.GetFileName(path);

            foreach (var lockName in new[] { $".~lock.{name}#", $"~${name}" })
            {
                string lockPath = Path.Combine(dir, lockName);
                if (File.Exists(lockPath))
                    throw new IOException(
                        $"{name} looks like it's open in LibreOffice or Excel. Close it there first so your change isn't overwritten. " +
                        $"(If it isn't open, delete the leftover lock file: {lockPath})");
            }
        }
    }
}
