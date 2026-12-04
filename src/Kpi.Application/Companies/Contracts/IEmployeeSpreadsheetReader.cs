namespace Kpi.Application.Companies;

public interface IEmployeeSpreadsheetReader
{
    IReadOnlyList<SpreadsheetRow> ReadFirstSheet(byte[] fileContent);
}
