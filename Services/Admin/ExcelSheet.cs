using ClosedXML.Excel;
using System.Globalization;

namespace Ecoex_Academy_Api.Services.Admin
{
    public record ExcelRow(int Number, IReadOnlyDictionary<string, string> Cells)
    {
        public string this[string column] => Cells.TryGetValue(column, out var value) ? value : "";
    }

    /// <summary>One column of an upload sheet. Choices, when given, become a drop-down list in that column of the template.</summary>
    public record ExcelColumn(string Name, bool Required, string Help, string Example, IReadOnlyList<string>? Choices = null);

    /// <summary>Builds the sample templates and reads uploaded .xlsx files.</summary>
    public static class ExcelSheet
    {
        public const long MaxBytes = 2 * 1024 * 1024;
        public const int MaxRows = 1000;
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        public static byte[] Template(string sheetName, IReadOnlyList<ExcelColumn> columns, params string[] notes)
        {
            using var book = new XLWorkbook();

            // The first sheet is the one that is read. It has only headings, so no sample data gets imported.
            var data = book.Worksheets.Add(sheetName);
            for (var i = 0; i < columns.Count; i++)
            {
                var cell = data.Cell(1, i + 1);
                cell.Value = columns[i].Name + (columns[i].Required ? "*" : "");
                cell.Style.Font.Bold = true;
                data.Column(i + 1).Width = 26;
                data.Column(i + 1).Style.NumberFormat.Format = "@";
            }
            data.SheetView.FreezeRows(1);

            // A column with choices gets a drop-down list, so the value is picked and cannot be mistyped.
            for (var i = 0; i < columns.Count; i++)
            {
                var choices = columns[i].Choices;
                if (choices == null || choices.Count == 0) continue;

                var lists = book.Worksheets.Contains(columns[i].Name + "s") ? book.Worksheet(columns[i].Name + "s") : book.Worksheets.Add(columns[i].Name + "s");
                lists.Cell(1, 1).Value = columns[i].Name;
                lists.Cell(1, 1).Style.Font.Bold = true;
                for (var c = 0; c < choices.Count; c++) lists.Cell(c + 2, 1).Value = choices[c];
                lists.Column(1).Width = 44;

                var validation = data.Range(2, i + 1, MaxRows + 1, i + 1).CreateDataValidation();
                validation.List(lists.Range(2, 1, choices.Count + 1, 1), true);
                validation.IgnoreBlanks = true;
                validation.ShowErrorMessage = true;
                validation.ErrorStyle = XLErrorStyle.Stop;
                validation.ErrorTitle = columns[i].Name;
                validation.ErrorMessage = "Please choose a value from the list.";
            }

            var help = book.Worksheets.Add("Instructions");
            help.Cell(1, 1).Value = "Column";
            help.Cell(1, 2).Value = "Required";
            help.Cell(1, 3).Value = "What to enter";
            help.Cell(1, 4).Value = "Example";
            help.Row(1).Style.Font.Bold = true;

            var row = 2;
            foreach (var column in columns)
            {
                help.Cell(row, 1).Value = column.Name;
                help.Cell(row, 2).Value = column.Required ? "Yes" : "No";
                help.Cell(row, 3).Value = column.Help;
                help.Cell(row, 4).Value = column.Example;
                row++;
            }

            row++;
            foreach (var note in notes.Append($"Up to {MaxRows} rows and 2 MB per file."))
                help.Cell(row++, 1).Value = note;

            help.Column(1).Width = 20;
            help.Column(2).Width = 10;
            help.Column(3).Width = 70;
            help.Column(4).Width = 30;

            using var stream = new MemoryStream();
            book.SaveAs(stream);
            return stream.ToArray();
        }

        /// <summary>Returns the filled rows, or the reason the whole file cannot be used.</summary>
        public static (List<ExcelRow> Rows, string? Error) Read(IFormFile? file, IReadOnlyList<ExcelColumn> columns)
        {
            var rows = new List<ExcelRow>();

            if (file == null || file.Length == 0) return (rows, "Choose an Excel file.");
            if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return (rows, "Only .xlsx files are allowed.");
            if (file.Length > MaxBytes) return (rows, "The file must be 2 MB or smaller.");

            try
            {
                using var stream = file.OpenReadStream();
                using var book = new XLWorkbook(stream);
                var sheet = book.Worksheets.First();

                var lastColumn = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
                var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i <= lastColumn; i++)
                {
                    var heading = sheet.Cell(1, i).GetString().Replace("*", "").Replace(" ", "");
                    var column = columns.FirstOrDefault(c => c.Name.Equals(heading, StringComparison.OrdinalIgnoreCase));
                    if (column != null) positions.TryAdd(column.Name, i);
                }

                var missing = columns.Where(c => c.Required && !positions.ContainsKey(c.Name)).Select(c => c.Name).ToList();
                if (missing.Count > 0)
                    return (rows, "Missing column: " + string.Join(", ", missing) + ". Please use the sample template.");

                var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
                for (var r = 2; r <= lastRow; r++)
                {
                    var cells = positions.ToDictionary(p => p.Key, p => Text(sheet.Cell(r, p.Value)), StringComparer.OrdinalIgnoreCase);
                    if (cells.Values.All(string.IsNullOrEmpty)) continue;

                    if (rows.Count == MaxRows) return (rows, $"The file has more than {MaxRows} rows. Please split it.");
                    rows.Add(new ExcelRow(r, cells));
                }
            }
            catch (Exception)
            {
                return (rows, "The file could not be read. Please use the sample template.");
            }

            return (rows, rows.Count == 0 ? "The file has no data rows." : null);
        }

        private static string Text(IXLCell cell)
        {
            // Formulas are not calculated here; the value saved in the file is used.
            if (cell.HasFormula) return cell.CachedValue.ToString(CultureInfo.InvariantCulture).Trim();
            if (cell.DataType == XLDataType.DateTime) return cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (cell.DataType == XLDataType.Number) return cell.GetDouble().ToString("0.##########", CultureInfo.InvariantCulture);
            return cell.GetString().Trim();
        }
    }

    public class ImportRowResult
    {
        public int Row { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public string Course { get; set; } = "";
        public decimal? Amount { get; set; }
        public int? PaymentId { get; set; }
        /// <summary>ready (check only), created, skipped or failed.</summary>
        public string Status { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public class ImportReport
    {
        public bool DryRun { get; set; }
        public List<ImportRowResult> Rows { get; } = new();
        public int Total => Rows.Count;
        public int Succeeded => Rows.Count(r => r.Status is "ready" or "created");
        public int Skipped => Rows.Count(r => r.Status == "skipped");
        public int Failed => Rows.Count(r => r.Status == "failed");

        // How many rows have each kind of duplicate. An import is saved only when no row has a problem.
        public int DuplicateEmails { get; set; }
        public int DuplicateMobiles { get; set; }
        public int DuplicatePurchases { get; set; }
    }
}
