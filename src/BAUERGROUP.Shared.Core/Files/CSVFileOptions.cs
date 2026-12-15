using System;

namespace BAUERGROUP.Shared.Core.Files
{
    internal static class CSVFileOptions
    {
        /// <summary>
        /// CsvHelper 34 separates fields with one character. The string parameter is kept so that callers of
        /// 4.x compile unchanged; a separator of several characters fails here instead of deep inside CsvHelper.
        /// </summary>
        internal static char ToSeparator(String delimiter)
        {
            if (delimiter == null || delimiter.Length != 1)
                throw new ArgumentException("The CSV delimiter must be exactly one character (CsvHelper 34 no longer supports separators of several characters).", nameof(delimiter));

            return delimiter[0];
        }
    }
}
