using System.Data;
using System.Globalization;
using ExcelDataReader;
using Kpi.Application.Companies;

namespace Kpi.Infrastructure.Companies;

public sealed class ExcelEmployeeSpreadsheetReader : IEmployeeSpreadsheetReader
{
    static ExcelEmployeeSpreadsheetReader()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    public IReadOnlyList<SpreadsheetRow> ReadFirstSheet(byte[] fileContent)
    {
        using var stream = new MemoryStream(fileContent, writable: false);
        using var reader = ExcelReaderFactory.CreateReader(stream);
        var workbook = reader.AsDataSet(new ExcelDataSetConfiguration
        {
            ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = true }
        });

        if (workbook.Tables.Count == 0) return [];
        var sheet = workbook.Tables[0];
        var rows = new List<SpreadsheetRow>();
        for (var index = 0; index < sheet.Rows.Count; index++)
        {
            var dataRow = sheet.Rows[index];
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            for (var columnIndex = 0; columnIndex < sheet.Columns.Count; columnIndex++)
            {
                var header = sheet.Columns[columnIndex].ColumnName;
                var value = dataRow[columnIndex];
                if (value is DBNull) continue;

                var converted = value switch
                {
                    DateTime dateTime => dateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString()
                };
                values[header] = converted;
            }

            if (values.Count > 0)
                rows.Add(new SpreadsheetRow(index + 2, values));
        }

        return rows;
    }
}
