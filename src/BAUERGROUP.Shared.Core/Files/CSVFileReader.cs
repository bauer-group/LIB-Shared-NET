using CsvHelper;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BAUERGROUP.Shared.Core.Files
{
    /// <summary>
    /// Reads records from a CSV file (CsvHelper 34).
    /// </summary>
    /// <remarks>
    /// Record types must be declared <c>[CsvRecord] public partial class</c>: CsvHelper 34 maps them with code that its
    /// source generator writes at compile time, and <see cref="ReadRecords{T}"/> throws
    /// <see cref="InvalidOperationException"/> for a type without a generated mapper. The generator comes with this
    /// package.
    /// </remarks>
    public class CSVFileReader : IDisposable
    {
        protected StreamReader? _sr;
        protected CsvReader? _cr;

        /// <param name="fileName">CSV file to read.</param>
        /// <param name="encoding">Encoding of the file (default: UTF-16 LE); a byte order mark overrides it.</param>
        /// <param name="delimiter">Field separator, exactly one character.</param>
        /// <param name="quote">Quote character.</param>
        /// <param name="quoteAllFields">Has no effect when reading; kept for source compatibility with <see cref="CSVFileWriter"/>.</param>
        /// <param name="culture">Culture for numbers and dates (default: <see cref="CultureInfo.CurrentCulture"/>).</param>
        /// <param name="hasHeader">Whether the first record is the header.</param>
        /// <exception cref="ArgumentException"><paramref name="delimiter"/> is not exactly one character.</exception>
        public CSVFileReader(String fileName, Encoding? encoding = null, String delimiter = @";", Char quote = '"', Boolean quoteAllFields = true, CultureInfo? culture = null, Boolean hasHeader = true)
        {
            var separator = CSVFileOptions.ToSeparator(delimiter);

            _sr = new StreamReader(fileName, encoding ?? Encoding.Unicode, true);
            _cr = CsvReader.Create(_sr, new CsvReaderOptions
            {
                HasHeader = hasHeader,
                CommentPrefix = '#',
                Separator = separator,
                Quote = quote,
                FormatProvider = culture ?? CultureInfo.CurrentCulture,
                ShouldSkipRecord = (row) => row.ToArray().All(String.IsNullOrWhiteSpace),
                TrimWhitespace = true,
                TrimInsideQuotes = true,
                SkipEmptyLines = true,
            }, leaveOpen: true);
        }

        public void Dispose()
        {
            if (_sr == null)
                return;

            _cr?.Dispose();
            _sr.Dispose();

            _cr = null;
            _sr = null;

            GC.SuppressFinalize(this);
        }

        public void Close()
        {
            Dispose();
        }

        /// <summary>
        /// Reads the records lazily. <typeparamref name="T"/> must be a <c>[CsvRecord] partial</c> type.
        /// </summary>
        public IEnumerable<T> ReadRecords<T>()
        {
            return _cr?.GetRecords<T>() ?? Enumerable.Empty<T>();
        }
    }
}
