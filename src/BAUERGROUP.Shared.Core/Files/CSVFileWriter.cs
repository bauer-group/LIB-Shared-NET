using CsvHelper;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BAUERGROUP.Shared.Core.Files
{
    /// <summary>
    /// Writes a CSV file (CsvHelper 34).
    /// </summary>
    /// <remarks>
    /// Record types for <see cref="WriteHeader{T}"/>, <see cref="WriteRecord{T}(T)"/> and
    /// <see cref="WriteRecords{T}(IEnumerable{T})"/> must be declared <c>[CsvRecord] public partial class</c>; other
    /// types throw <see cref="InvalidOperationException"/>. Records reach the file on <see cref="Dispose"/> at the latest.
    /// </remarks>
    public class CSVFileWriter : IDisposable
    {
        protected StreamWriter? _sw;
        protected CsvWriter? _cw;

        /// <param name="fileName">CSV file to write.</param>
        /// <param name="encoding">Encoding of the file (default: UTF-16 LE).</param>
        /// <param name="appendFile">Append to an existing file instead of replacing it.</param>
        /// <param name="delimiter">Field separator, exactly one character.</param>
        /// <param name="quote">Quote character.</param>
        /// <param name="quoteAllFields">Quote every field; otherwise only fields that need it (separator, quote or line break).</param>
        /// <param name="culture">Culture for numbers (default: <see cref="CultureInfo.CurrentCulture"/>).</param>
        /// <param name="hasHeader">Whether <see cref="WriteRecords{T}(IEnumerable{T})"/> writes the header first.</param>
        /// <exception cref="ArgumentException"><paramref name="delimiter"/> is not exactly one character.</exception>
        public CSVFileWriter(String fileName, Encoding? encoding = null, Boolean appendFile = false, String delimiter = @";", Char quote = '"', Boolean quoteAllFields = true, CultureInfo? culture = null, Boolean hasHeader = true)
        {
            var separator = CSVFileOptions.ToSeparator(delimiter);

            _sw = new StreamWriter(fileName, appendFile, encoding ?? Encoding.Unicode);
            _cw = CsvWriter.Create(_sw, new CsvWriterOptions
            {
                HasHeader = hasHeader,
                Separator = separator,
                Quote = quote,
                Quoting = quoteAllFields ? CsvQuoting.Always : CsvQuoting.WhenNeeded,
                FormatProvider = culture ?? CultureInfo.CurrentCulture,
            }, leaveOpen: true);
        }

        public void Dispose()
        {
            if (_sw == null)
                return;

            // The CSV writer buffers records itself: dispose it first so it flushes into the stream writer.
            _cw?.Dispose();
            _sw.Dispose();

            _cw = null;
            _sw = null;

            GC.SuppressFinalize(this);
        }

        public void Close()
        {
            Dispose();
        }

        /// <summary>
        /// Writes the header of <typeparamref name="T"/> and ends the line.
        /// </summary>
        public void WriteHeader<T>()
        {
            _cw?.WriteHeader<T>();
        }

        /// <summary>
        /// Writes one record and ends the line.
        /// </summary>
        public void WriteRecord<T>(T entry)
        {
            _cw?.WriteRecord(entry);
        }

        /// <summary>
        /// Writes the records, with the header first when the writer was created with <c>hasHeader</c>.
        /// </summary>
        public void WriteRecords<T>(IEnumerable<T> entries)
        {
            _cw?.WriteRecords(entries);
        }

        public void WriteField<T>(T entry)
        {
            _cw?.WriteField(entry);
        }

        /// <summary>
        /// Ends the record started with <see cref="WriteField{T}(T)"/>. Does nothing when no field was written:
        /// <see cref="WriteHeader{T}"/> and <see cref="WriteRecord{T}(T)"/> end their line themselves since
        /// CsvHelper 34, so code that still calls <c>NextRecord()</c> after them keeps working.
        /// </summary>
        public void NextRecord()
        {
            if (_cw != null && _cw.FieldCount > 0)
                _cw.EndRecord();
        }
    }
}
