using Api.Data;
using ClosedXML.Excel;

namespace Api.Services;

public static class RosterWorkbook
{
    public static byte[] Create(RegistrationType type, List<Member> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet(type + "s");
        bool players = type == RegistrationType.Player;
        string[] labels = ["Name", "Email", "Phone", "Status", "Fee (INR)", "Franchise"];
        if (players) labels = [.. labels, "Auction number", "Position", "Jersey size"];
        for (var col = 0; col < labels.Length; col++)
        {
            sheet.Cell(1, col + 1).Value = labels[col];
            sheet.Column(col + 1).Width = col == 1 ? 36 : 21;
        }
        var header = sheet.Range(1, 1, 1, labels.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#C3FA25");
        sheet.SheetView.FreezeRows(1);
        int index = 1;
        foreach (var row in rows)
        {
            index++;
            // Assign typed values so names remain text and phone numbers retain leading zeros.
            sheet.Cell(index, 1).Value = row.Name;
            sheet.Cell(index, 2).Value = row.Email;
            sheet.Cell(index, 3).Value = row.Phone;
            sheet.Cell(index, 4).Value = row.IsDemo ? $"{row.Status} (test)" : row.Status.ToString();
            sheet.Cell(index, 5).Value = row.IsDemo ? 0 : row.Fee;
            sheet.Cell(index, 6).Value = row.Franchise;
            if (!players) continue;
            sheet.Cell(index, 7).Value = row.AuctionNumber;
            sheet.Cell(index, 8).Value = row.Position;
            sheet.Cell(index, 9).Value = row.JerseySize;
        }
        sheet.Range(1, 1, index, labels.Length).SetAutoFilter();
        using var buffer = new MemoryStream();
        workbook.SaveAs(buffer);
        return buffer.ToArray();
    }
}
