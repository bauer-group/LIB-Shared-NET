using System.Globalization;
using System.Text;
using BAUERGROUP.Shared.Core.Files;
using CsvHelper;

namespace BAUERGROUP.Shared.Test.Core;

/// <summary>
/// CSVFileReader / CSVFileWriter on CsvHelper 34. The record type is mapped by the CsvHelper source generator,
/// which reaches this project through BAUERGROUP.Shared.Core (PrivateAssets="none") - these tests fail with
/// "no mapper" if it stops flowing to consumers.
/// </summary>
public class CSVFileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BGCSVFileTests", Guid.NewGuid().ToString("N"));

    public CSVFileTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string NewFile() => Path.Combine(_root, Guid.NewGuid().ToString("N") + ".csv");

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static readonly CsvTestRecord[] Records =
    {
        new() { Id = 1, Name = "Widget; large", Price = 1.5m },
        new() { Id = 2, Name = "Say \"hi\"", Price = 1234.25m },
    };

    [Fact]
    public void WriteRecords_ThenReadRecords_ShouldRoundTrip()
    {
        var file = NewFile();

        using (var writer = new CSVFileWriter(file, culture: German))
            writer.WriteRecords(Records);

        using var reader = new CSVFileReader(file, culture: German);
        reader.ReadRecords<CsvTestRecord>().Should().BeEquivalentTo(Records);
    }

    [Fact]
    public void Writer_Defaults_ShouldWriteUtf16WithSemicolonQuotedFieldsAndCultureNumbers()
    {
        var file = NewFile();

        using (var writer = new CSVFileWriter(file, culture: German))
            writer.WriteRecords(Records);

        var bytes = File.ReadAllBytes(file);
        bytes.Take(2).Should().Equal(0xFF, 0xFE); // UTF-16 LE byte order mark, as in 4.x

        File.ReadAllLines(file, Encoding.Unicode).Should().Equal(
            "\"Id\";\"Name\";\"Price\"",
            "\"1\";\"Widget; large\";\"1,5\"",
            "\"2\";\"Say \"\"hi\"\"\";\"1234,25\"");
    }

    [Fact]
    public void Writer_WithoutQuoteAllFields_ShouldQuoteOnlyFieldsThatNeedIt()
    {
        var file = NewFile();

        using (var writer = new CSVFileWriter(file, quoteAllFields: false, culture: CultureInfo.InvariantCulture))
            writer.WriteRecords(Records);

        File.ReadAllLines(file, Encoding.Unicode).Should().Equal(
            "Id;Name;Price",
            "1;\"Widget; large\";1.5",
            "2;\"Say \"\"hi\"\"\";1234.25");
    }

    [Fact]
    public void Writer_4xCallPattern_WithNextRecordAfterHeaderAndRecord_ShouldNotWriteEmptyLines()
    {
        var file = NewFile();

        using (var writer = new CSVFileWriter(file, quoteAllFields: false, culture: CultureInfo.InvariantCulture))
        {
            writer.WriteHeader<CsvTestRecord>();
            writer.NextRecord();
            foreach (var record in Records)
            {
                writer.WriteRecord(record);
                writer.NextRecord();
            }
        }

        File.ReadAllLines(file, Encoding.Unicode).Should().HaveCount(3);
        using var reader = new CSVFileReader(file, culture: CultureInfo.InvariantCulture);
        reader.ReadRecords<CsvTestRecord>().Should().BeEquivalentTo(Records);
    }

    [Fact]
    public void Writer_WriteFieldAndNextRecord_ShouldEndTheRecord()
    {
        var file = NewFile();

        using (var writer = new CSVFileWriter(file, quoteAllFields: false, culture: CultureInfo.InvariantCulture))
        {
            writer.WriteField("a");
            writer.WriteField(42);
            writer.NextRecord();
            writer.WriteField("b");
            writer.WriteField(7);
            writer.NextRecord();
        }

        File.ReadAllLines(file, Encoding.Unicode).Should().Equal("a;42", "b;7");
    }

    [Fact]
    public void Reader_ShouldSkipCommentsBlankAndWhitespaceOnlyRecordsAndTrimFields()
    {
        var file = NewFile();
        File.WriteAllText(file,
            "Id;Name;Price\r\n" +
            "# a comment\r\n" +
            "  1 ;\"  Widget  \"; 1,5\r\n" +
            "\r\n" +
            " ; ; \r\n" +
            "2;Gadget;2\r\n",
            Encoding.Unicode);

        using var reader = new CSVFileReader(file, culture: German);
        reader.ReadRecords<CsvTestRecord>().Should().BeEquivalentTo(new[]
        {
            new CsvTestRecord { Id = 1, Name = "Widget", Price = 1.5m },
            new CsvTestRecord { Id = 2, Name = "Gadget", Price = 2m },
        });
    }

    [Fact]
    public void Reader_WithUtf8Encoding_ShouldReadUtf8File()
    {
        var file = NewFile();
        File.WriteAllText(file, "Id;Name;Price\n1;Grüße;0,5\n", new UTF8Encoding(false));

        using var reader = new CSVFileReader(file, Encoding.UTF8, culture: German);
        reader.ReadRecords<CsvTestRecord>().Single().Name.Should().Be("Grüße");
    }

    [Theory]
    [InlineData("")]
    [InlineData("||")]
    public void Constructors_WithSeparatorOfOtherThanOneCharacter_ShouldThrowArgumentException(string delimiter)
    {
        var file = NewFile();

        Action writer = () => new CSVFileWriter(file, delimiter: delimiter).Dispose();
        Action reader = () => new CSVFileReader(file, delimiter: delimiter).Dispose();

        writer.Should().Throw<ArgumentException>().WithParameterName("delimiter");
        reader.Should().Throw<ArgumentException>().WithParameterName("delimiter");
    }
}

[CsvRecord]
public partial class CsvTestRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
}
