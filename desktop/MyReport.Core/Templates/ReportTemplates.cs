using System.Text.Json;
using MyReport.Model;
using static MyReport.Templates.Col;

namespace MyReport.Templates;

/// <summary>A ready-made report for a line of business.</summary>
/// <param name="Id">Stable id, e.g. <c>acc.trial-balance</c> (the AI discovery refers to templates by it).</param>
/// <param name="Keywords">Extra words to search by, besides the name and description.</param>
public sealed record ReportTemplate(string Id, string Category, string Name, string Description, string Keywords, Func<ReportDefinition> Build)
{
    private IReadOnlyList<string>? _fields;

    /// <summary>The fields of the template's sample data: the columns a real data source must provide.</summary>
    public IReadOnlyList<string> Fields => _fields ??= ReportTemplates.FieldsOf(Build());
}

/// <summary>
/// Report templates for accounting, HR, freight forwarding and shipping agencies. Each one is a complete report with
/// sample data stored in it (pasted JSON), so it previews at once; Report › Data source swaps in the real data, with
/// the same field names.
/// </summary>
public static class ReportTemplates
{
    public const string Accounting = "Accounting", Hr = "HR", Forwarding = "Freight forwarding", ShippingAgency = "Shipping agency";
    public static readonly string[] Categories = [Accounting, Hr, Forwarding, ShippingAgency];

    public static string CategoryDescription(string category) => category switch
    {
        Accounting => "Trial balance, general ledger, receivables aging and expense analysis.",
        Hr => "Employee directory, payroll register, leave balances and headcount.",
        Forwarding => "Shipment register, job profitability and trade lanes for freight forwarders.",
        ShippingAgency => "Port calls, disbursement accounts, cargo manifests and demurrage for ship agents.",
        _ => "",
    };

    /// <summary>The colour each category's reports are drawn in.</summary>
    public static (string Accent, string Soft) Colors(string category) => category switch
    {
        Accounting => ("#1f3a68", "#e8eef8"),
        Hr => ("#0f766e", "#e6f4f1"),
        Forwarding => ("#b45309", "#fdf3e7"),
        _ => ("#0e7490", "#e6f6f9"),
    };

    public static IReadOnlyList<ReportTemplate> All { get; } =
    [
        new("acc.trial-balance", Accounting, "Trial Balance", "Debit and credit balances of every account, grouped by account class, with a balance check.",
            "ledger accounts chart of accounts closing month end debit credit balance sheet", TrialBalance),
        new("acc.general-ledger", Accounting, "General Ledger", "Journal lines per account with debit, credit and the net movement of each account.",
            "journal entries transactions postings account movement", GeneralLedger),
        new("acc.ar-aging", Accounting, "Receivables Aging", "Open invoices per customer in Current, 1–30, 31–60, 61–90 and over-90-day buckets.",
            "accounts receivable debtors overdue collections credit control invoices aging", ReceivablesAging),
        new("acc.expenses", Accounting, "Expense Analysis", "Expenses by category and cost center with a chart and a category × cost center cross table.",
            "costs spending vendors cost center budget opex", ExpenseAnalysis),

        new("hr.directory", Hr, "Employee Directory", "Employees by department with job title, hire date, phone and email.",
            "staff people contacts phone list departments", EmployeeDirectory),
        new("hr.payroll", Hr, "Payroll Register", "Monthly pay per employee: basic, allowances, overtime, gross, deductions and net, by department.",
            "salary salaries wages payslip payroll gross net deductions allowances overtime WPS", PayrollRegister),
        new("hr.leave", Hr, "Leave Balances", "Entitled, taken, pending and remaining leave per employee and leave type; low balances highlighted.",
            "vacation annual leave sick leave absence time off", LeaveBalances),
        new("hr.headcount", Hr, "Headcount Summary", "Headcount by department, status, gender and nationality, with new hires this year.",
            "workforce staff count diversity nationality saudization emiratization turnover", Headcount),

        new("fwd.shipments", Forwarding, "Shipment Register", "Every job by transport mode: route, carrier, ETD/ETA, weight and status; delays in red.",
            "freight forwarding jobs bookings sea air road FCL LCL import export tracking status", ShipmentRegister),
        new("fwd.profit", Forwarding, "Job Profitability", "Revenue, cost, profit and margin per job and customer; loss-making jobs highlighted.",
            "profit margin revenue cost job costing customer profitability P&L", JobProfitability),
        new("fwd.lanes", Forwarding, "Trade Lanes & Volumes", "Shipments, weight, volume and TEU per trade lane and customer, with a lane × mode cross table.",
            "lanes routes volume TEU CBM customers analysis tonnage", TradeLanes),

        new("sa.port-calls", ShippingAgency, "Vessel Port Calls", "Port calls per principal: vessel, voyage, berth, ETA/ATA/ATD, cargo moves and agency fees.",
            "ship agency vessel call line agency berth ETA ATA ATD voyage port", PortCalls),
        new("sa.da", ShippingAgency, "Disbursement Account (DA)", "Proforma against final port costs for one call, by section, with the balance due.",
            "proforma DA FDA PDA port costs pilotage towage port dues husbandry agency fee", DisbursementAccount),
        new("sa.manifest", ShippingAgency, "Cargo Manifest", "Containers per bill of lading: size, seal, packages, commodity, weight and volume.",
            "manifest bill of lading B/L containers seal TEU cargo customs CUSCAR", CargoManifest),
        new("sa.dnd", ShippingAgency, "Demurrage & Detention", "Container days used against free time, chargeable days and amounts per customer.",
            "demurrage detention D&D free time container return equipment control", DemurrageDetention),
    ];

    public static ReportTemplate? Find(string id) => All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The field names of a report's pasted sample data (the first row).</summary>
    public static IReadOnlyList<string> FieldsOf(ReportDefinition r)
    {
        try
        {
            using var doc = JsonDocument.Parse(r.DataSource.Inline);
            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0)
                return items[0].EnumerateObject().Select(p => p.Name).ToList();
        }
        catch (JsonException) { }
        return [];
    }

    // ── sample data helpers ─────────────────────────────────────────────────────────────────────────

    private static readonly DateTime Base = new(2026, 11, 1);
    private static string D(int days) => Base.AddDays(days).ToString("yyyy-MM-dd");
    private static double R2(double v) => Math.Round(v, 2);
    private static T Pick<T>(Random r, IReadOnlyList<T> items) => items[r.Next(items.Count)];

    private static TemplateBuilder Builder(string category, string name, bool landscape = false)
    {
        var (accent, soft) = Colors(category);
        return new TemplateBuilder(name, accent, soft, landscape);
    }

    // ── accounting ──────────────────────────────────────────────────────────────────────────────────

    private static ReportDefinition TrialBalance()
    {
        (int Class, string Type, string Code, string Name, bool Debit, double Amount)[] accounts =
        [
            (1, "Assets", "1010", "Cash at bank", true, 184250), (1, "Assets", "1020", "Petty cash", true, 2500),
            (1, "Assets", "1100", "Accounts receivable", true, 96400), (1, "Assets", "1200", "Inventory", true, 58300),
            (1, "Assets", "1500", "Equipment", true, 142000), (1, "Assets", "1510", "Accumulated depreciation", false, 38600),
            (2, "Liabilities", "2010", "Accounts payable", false, 61200), (2, "Liabilities", "2100", "VAT payable", false, 14350),
            (2, "Liabilities", "2200", "Accrued expenses", false, 9800), (2, "Liabilities", "2500", "Bank loan", false, 90000),
            (3, "Equity", "3010", "Share capital", false, 150000),
            (4, "Revenue", "4010", "Sales revenue", false, 412600), (4, "Revenue", "4020", "Service revenue", false, 86300),
            (5, "Expenses", "5010", "Cost of sales", true, 238900), (5, "Expenses", "5100", "Salaries and wages", true, 118400),
            (5, "Expenses", "5200", "Rent", true, 36000), (5, "Expenses", "5300", "Utilities", true, 7850),
            (5, "Expenses", "5400", "Depreciation", true, 12700), (5, "Expenses", "5500", "Marketing", true, 15600),
        ];
        var rows = accounts.Select(a => new { Class = a.Class, AccountType = a.Type, AccountCode = a.Code, AccountName = a.Name, Debit = a.Debit ? a.Amount : 0, Credit = a.Debit ? 0 : a.Amount }).ToList();
        var retained = rows.Sum(x => x.Debit) - rows.Sum(x => x.Credit); // makes the sample balance
        rows.Insert(11, new { Class = 3, AccountType = "Equity", AccountCode = "3100", AccountName = "Retained earnings", Debit = 0d, Credit = retained });

        var b = Builder(Accounting, "Trial Balance")
            .Data(rows)
            .Title("Trial Balance", "All accounts as at the end of the period")
            .Kpis(("Total debit", "sum(Debit)", "number"), ("Total credit", "sum(Credit)", "number"), ("Difference", "sum(Debit) - sum(Credit)", "number"));
        var cols = b.Columns(Text("Code", "AccountCode", 0.8), Text("Account", "AccountName", 3), Num("Debit", "Debit", 1.2), Num("Credit", "Credit", 1.2), Num("Balance", "Debit - Credit", 1.2));
        b.Sort("AccountCode").Group("Class", "{AccountType}", cols, "Total {AccountType}").Stripes()
            .GrandTotal(cols, "Grand total")
            .FooterNote("{iif(round(sum(Debit) - sum(Credit), 2) == 0, \"✓ The trial balance is in balance.\", \"⚠ Out of balance by \" + format(sum(Debit) - sum(Credit), \"number\", 2))}", "#15803d", true);
        return b.Done();
    }

    private static ReportDefinition GeneralLedger()
    {
        var rnd = new Random(11);
        string[] accounts = ["1010 Cash at bank", "1100 Accounts receivable", "4010 Sales revenue", "5100 Salaries and wages", "5200 Rent"];
        string[][] texts =
        [
            ["Customer receipt", "Supplier payment", "Bank charges", "Transfer to petty cash", "Customer receipt"],
            ["Invoice INV-{0}", "Receipt RC-{0}", "Credit note CN-{0}", "Invoice INV-{0}"],
            ["Invoice INV-{0}", "Credit note CN-{0}", "Invoice INV-{0}"],
            ["November payroll", "Overtime accrual", "End of service provision"],
            ["Office rent November", "Warehouse rent November"],
        ];
        var rows = new List<object>();
        var jv = 2400;
        for (var a = 0; a < accounts.Length; a++)
            for (var i = 0; i < 5 + rnd.Next(4); i++)
            {
                var text = string.Format(Pick(rnd, texts[a]), 1000 + rnd.Next(900));
                var amount = R2(500 + rnd.NextDouble() * (a == 3 ? 40000 : 15000));
                var debit = a switch { 0 => text.Contains("receipt"), 1 => text.StartsWith("Invoice"), 2 => text.StartsWith("Credit"), _ => true };
                rows.Add(new { Account = accounts[a], Date = D(rnd.Next(0, 29)), JournalNo = $"JV-{jv++}", Description = text, Debit = debit ? amount : 0, Credit = debit ? 0 : amount });
            }
        var b = Builder(Accounting, "General Ledger")
            .Data(rows)
            .Title("General Ledger", "Journal lines per account for the period");
        var cols = b.Columns(Date("Date", "Date"), Text("Journal", "JournalNo", 1), Text("Description", "Description", 3), Num("Debit", "Debit", 1.2), Num("Credit", "Credit", 1.2), Num("Net", "Debit - Credit", 1.2));
        b.Sort("Date").Group("Account", "{Account}", cols, "Movement · {count()} lines").Stripes().GrandTotal(cols, "Total all accounts");
        return b.Done();
    }

    private static ReportDefinition ReceivablesAging()
    {
        var rnd = new Random(5);
        string[] customers = ["Al Noor Trading", "Blue Coast Logistics", "Delta Foods", "Gulf Star Contracting", "Horizon Retail", "Nile Pharma"];
        var rows = new List<object>();
        var no = 5100;
        foreach (var c in customers)
            for (var i = 0; i < 2 + rnd.Next(4); i++)
            {
                var days = rnd.Next(-25, 150);
                var invoiceDate = -days - 30;
                var bucket = days <= 0 ? "Current" : days <= 30 ? "1–30 days" : days <= 60 ? "31–60 days" : days <= 90 ? "61–90 days" : "Over 90 days";
                rows.Add(new { Customer = c, InvoiceNo = $"INV-{no++}", InvoiceDate = D(invoiceDate), DueDate = D(invoiceDate + 30), DaysOverdue = days, AgingBucket = bucket, Balance = R2(800 + rnd.NextDouble() * 24000) });
            }
        var b = Builder(Accounting, "Receivables Aging", landscape: true)
            .Data(rows)
            .Title("Accounts Receivable Aging", "Open invoices by customer and days overdue")
            .Kpis(("Total outstanding", "sum(Balance)", "number"), ("Overdue", "sum(iif(DaysOverdue > 0, Balance, 0))", "number"),
                ("Over 90 days", "sum(iif(DaysOverdue > 90, Balance, 0))", "number"), ("Customers", "distinctcount(Customer)", "number"))
            .Chart(new ChartSpec { Type = "doughnut", Title = "Outstanding by age", CategoryField = "AgingBucket", ValueFields = ["Balance"], Aggregate = "sum", Sort = "category", ShowValues = true, ValueFormat = new FormatSpec { Kind = "number", Decimals = 0 } }, height: 200, width: 520);
        var cols = b.Columns(Text("Invoice", "InvoiceNo", 1), Date("Date", "InvoiceDate", 1), Date("Due", "DueDate", 1), Num("Days", "DaysOverdue", 0.6, 0, false),
            Num("Current", "iif(DaysOverdue <= 0, Balance, 0)"), Num("1–30", "iif(DaysOverdue > 0 && DaysOverdue <= 30, Balance, 0)"),
            Num("31–60", "iif(DaysOverdue > 30 && DaysOverdue <= 60, Balance, 0)"), Num("61–90", "iif(DaysOverdue > 60 && DaysOverdue <= 90, Balance, 0)"),
            Num("Over 90", "iif(DaysOverdue > 90, Balance, 0)"), Num("Balance", "Balance", 1.2));
        b.Sort("DueDate").Group("Customer", "{Customer}", cols, "{count()} open invoices")
            .RowRule("DaysOverdue > 90", "#b91c1c", "#fdecec", bold: true).Stripes()
            .GrandTotal(cols, "Total receivables");
        return b.Done();
    }

    private static ReportDefinition ExpenseAnalysis()
    {
        var rnd = new Random(3);
        (string Category, string[] Vendors, double Max)[] cats =
        [
            ("Travel", ["Saudia", "Emirates", "Booking.com"], 4000), ("Office supplies", ["Jarir Bookstore", "Office Depot"], 900),
            ("IT & software", ["Microsoft", "Amazon Web Services", "Zoho"], 6000), ("Utilities", ["Electricity Co.", "Water Authority", "STC"], 2500),
            ("Fuel & vehicles", ["ADNOC", "Aldrees", "Fleet Garage"], 1800), ("Professional fees", ["Audit & Co.", "Legal Partners"], 9000),
        ];
        string[] centers = ["Head office", "Operations", "Sales", "Warehouse"];
        var rows = new List<object>();
        foreach (var c in cats)
            for (var i = 0; i < 3 + rnd.Next(4); i++)
                rows.Add(new { Date = D(rnd.Next(0, 29)), Category = c.Category, CostCenter = Pick(rnd, centers), Vendor = Pick(rnd, c.Vendors), Description = $"{c.Category} — {Pick(rnd, c.Vendors)}", Amount = R2(100 + rnd.NextDouble() * c.Max) });
        var b = Builder(Accounting, "Expense Analysis")
            .Data(rows)
            .Title("Expense Analysis", "Expenses by category and cost center")
            .Kpis(("Total expenses", "sum(Amount)", "number"), ("Transactions", "count()", "number"), ("Average", "avg(Amount)", "number"))
            .Chart(new ChartSpec { Type = "hbar", Title = "Expenses by category", CategoryField = "Category", ValueFields = ["Amount"], Aggregate = "sum", Sort = "valueDesc", ShowValues = true, ShowLegend = false }, height: 200);
        var cols = b.Columns(Date("Date", "Date"), Text("Vendor", "Vendor", 2), Text("Cost center", "CostCenter", 1.4), Text("Description", "Description", 2.6), Num("Amount", "Amount", 1.2));
        b.Sort("Date").Group("Category", "{Category}", cols, "{count()} transactions").Stripes().GrandTotal(cols, "Total expenses")
            .Crosstab("Category × cost center", new CrossTabSpec { RowField = "Category", ColumnField = "CostCenter", ValueField = "Amount", Aggregate = "sum", CornerText = "Category", ValueFormat = new FormatSpec { Kind = "number", Decimals = 0 } });
        return b.Done();
    }

    // ── HR ──────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Employee(string EmployeeNo, string Name, string Department, string JobTitle, string HireDate, string Phone, string Email, string Status, string Gender, string Nationality, double BasicSalary);

    private static List<Employee> Employees()
    {
        var rnd = new Random(21);
        (string Dept, string[] Jobs, double Pay)[] depts =
        [
            ("Finance", ["Chief Accountant", "Accountant", "AP Clerk", "Treasury Officer"], 9000),
            ("Human Resources", ["HR Manager", "HR Officer", "Recruiter"], 8500),
            ("Operations", ["Operations Manager", "Shipment Coordinator", "Customs Clerk", "Documentation Officer", "Warehouse Supervisor"], 7000),
            ("Sales", ["Sales Manager", "Account Executive", "Customer Service Agent"], 8000),
            ("IT", ["IT Manager", "Systems Administrator", "Developer"], 10000),
        ];
        string[] first = ["Ahmed", "Sara", "Omar", "Mona", "Khaled", "Fatima", "Youssef", "Layla", "Hassan", "Nour", "Tariq", "Reem", "Ali", "Huda", "Karim", "Dina", "Faisal", "Amal", "Samir", "Rania", "John", "Priya", "Ravi", "Grace"];
        string[] last = ["Hassan", "Al-Harbi", "Mahmoud", "Saleh", "Ibrahim", "Al-Qahtani", "Nasser", "Mansour", "Fathy", "Khan", "Pereira", "Thomas"];
        string[] nationalities = ["Saudi", "Egyptian", "Emirati", "Jordanian", "Indian", "Filipino", "Pakistani"];
        var list = new List<Employee>();
        var no = 1001;
        foreach (var d in depts)
            foreach (var job in d.Jobs)
                for (var i = 0; i < (job.Contains("Manager") || job.StartsWith("Chief") ? 1 : 1 + rnd.Next(3)); i++)
                {
                    var f = Pick(rnd, first);
                    var l = Pick(rnd, last);
                    var female = Array.IndexOf(first, f) % 2 == 1 && Array.IndexOf(first, f) < 20 || f is "Priya" or "Grace";
                    var status = rnd.Next(12) switch { 0 => "On leave", 1 => "Probation", _ => "Active" };
                    var senior = job.Contains("Manager") || job.StartsWith("Chief") ? 1.9 : 1;
                    list.Add(new Employee($"E{no++}", $"{f} {l}", d.Dept, job, D(-rnd.Next(30, 3650)), $"+966 5{rnd.Next(10000000, 99999999)}",
                        $"{f.ToLowerInvariant()}.{l.ToLowerInvariant().Replace("al-", "")}@example.com", status, female ? "Female" : "Male", Pick(rnd, nationalities),
                        Math.Round(d.Pay * senior * (0.8 + rnd.NextDouble() * 0.5) / 50) * 50));
                }
        return list;
    }

    private static ReportDefinition EmployeeDirectory()
    {
        var b = Builder(Hr, "Employee Directory")
            .Data(Employees().Select(e => (object)new { e.EmployeeNo, e.Name, e.Department, e.JobTitle, e.HireDate, e.Phone, e.Email, e.Status }))
            .Title("Employee Directory", "Contact list by department");
        var cols = b.Columns(Text("No.", "EmployeeNo", 0.7), Text("Name", "Name", 1.8), Text("Job title", "JobTitle", 1.9), Date("Hired", "HireDate", 1), Text("Phone", "Phone", 1.4), Text("Email", "Email", 2.4));
        b.Sort("Name").Group("Department", "{Department}", cols, "{count()} employees")
            .RowRule("Status == \"On leave\"", "#6b7280", "", italic: true).Stripes()
            .GrandTotal(cols, "{count()} employees in {distinctcount(Department)} departments");
        return b.Done();
    }

    private static ReportDefinition PayrollRegister()
    {
        var rnd = new Random(8);
        var rows = Employees().Select(e =>
        {
            var basic = e.BasicSalary;
            var overtime = rnd.Next(3) == 0 ? R2(basic / 30 / 8 * 1.5 * rnd.Next(4, 20)) : 0;
            return (object)new
            {
                Period = "November 2026", e.Department, e.EmployeeNo, e.Name, e.JobTitle, Basic = basic, Housing = R2(basic * 0.25), Transport = R2(basic * 0.1),
                Overtime = overtime, Deductions = R2(basic * (e.Nationality == "Saudi" ? 0.0975 : 0.02) + (rnd.Next(6) == 0 ? 500 : 0)),
            };
        });
        var b = Builder(Hr, "Payroll Register", landscape: true)
            .Data(rows)
            .Title("Payroll Register", "Period: {first(Period)}")
            .Kpis(("Employees", "count()", "number"), ("Gross pay", "sum(Basic + Housing + Transport + Overtime)", "number"),
                ("Deductions", "sum(Deductions)", "number"), ("Net pay", "sum(Basic + Housing + Transport + Overtime - Deductions)", "number"));
        var cols = b.Columns(Text("No.", "EmployeeNo", 0.7), Text("Name", "Name", 1.8), Text("Job title", "JobTitle", 1.8), Num("Basic", "Basic"), Num("Housing", "Housing"),
            Num("Transport", "Transport"), Num("Overtime", "Overtime"), Num("Gross", "Basic + Housing + Transport + Overtime", 1.1),
            Num("Deductions", "Deductions"), Num("Net pay", "Basic + Housing + Transport + Overtime - Deductions", 1.2));
        b.Sort("Name").Group("Department", "{Department}", cols, "{count()} employees").Stripes().GrandTotal(cols, "Total payroll");
        var rf = b.Band("reportFooter");
        rf.Elements.AddRange([
            TemplateBuilder.E("text", 0, 70, 260, 20, "Prepared by: ______________________", e => e.Style.Color = TemplateBuilder.Muted),
            TemplateBuilder.E("text", 380, 70, 260, 20, "Approved by: ______________________", e => e.Style.Color = TemplateBuilder.Muted),
        ]);
        rf.Height = 100;
        return b.Done();
    }

    private static ReportDefinition LeaveBalances()
    {
        var rnd = new Random(13);
        var rows = new List<object>();
        foreach (var e in Employees())
        {
            rows.Add(new { e.EmployeeNo, e.Name, e.Department, LeaveType = "Annual", Entitled = 30, Taken = rnd.Next(0, 29), Pending = rnd.Next(3) == 0 ? rnd.Next(1, 6) : 0 });
            if (rnd.Next(3) == 0) rows.Add(new { e.EmployeeNo, e.Name, e.Department, LeaveType = "Sick", Entitled = 15, Taken = rnd.Next(1, 10), Pending = 0 });
        }
        var b = Builder(Hr, "Leave Balances")
            .Data(rows)
            .Title("Leave Balances", "Entitled, taken and remaining days per employee")
            .Kpis(("Days taken", "sum(Taken)", "number"), ("Days pending", "sum(Pending)", "number"), ("Days remaining", "sum(Entitled - Taken - Pending)", "number"));
        var cols = b.Columns(Text("No.", "EmployeeNo", 0.7), Text("Name", "Name", 2), Text("Leave type", "LeaveType", 1), Num("Entitled", "Entitled", 0.8, 0),
            Num("Taken", "Taken", 0.8, 0), Num("Pending", "Pending", 0.8, 0), Num("Remaining", "Entitled - Taken - Pending", 0.9, 0));
        b.Sort("Name").Group("Department", "{Department}", cols, "Department total")
            .RowRule("Entitled - Taken - Pending <= 2", "#b45309", "#fff4e0", bold: true).Stripes()
            .GrandTotal(cols, "All employees")
            .Crosstab("Days taken by department and leave type", new CrossTabSpec { RowField = "Department", ColumnField = "LeaveType", ValueField = "Taken", Aggregate = "sum", CornerText = "Department" });
        return b.Done();
    }

    private static ReportDefinition Headcount()
    {
        var b = Builder(Hr, "Headcount Summary")
            .Data(Employees().Select(e => (object)new { e.EmployeeNo, e.Name, e.Department, e.JobTitle, e.HireDate, e.Status, e.Gender, e.Nationality }))
            .Title("Headcount Summary", "Workforce by department, status, gender and nationality")
            .Kpis(("Headcount", "count()", "number"), ("Active", "sum(iif(Status == \"Active\", 1, 0))", "number"),
                ("New hires in 2026", "sum(iif(year(HireDate) == 2026, 1, 0))", "number"), ("Nationalities", "distinctcount(Nationality)", "number"))
            .Chart(new ChartSpec { Type = "bar", Title = "Employees per department", CategoryField = "Department", Aggregate = "count", Sort = "valueDesc", ShowValues = true, ShowLegend = false }, height: 210, width: 420, sameRow: true)
            .Chart(new ChartSpec { Type = "doughnut", Title = "Nationalities", CategoryField = "Nationality", Aggregate = "count", Sort = "valueDesc", ShowValues = true }, height: 210, x: 438);
        var cols = b.Columns(Text("Name", "Name", 2), Text("Job title", "JobTitle", 2), Date("Hired", "HireDate", 1), Text("Status", "Status", 1), Text("Gender", "Gender", 0.8), Text("Nationality", "Nationality", 1.1));
        b.Sort("Name").Group("Department", "{Department} · {count()} employees", cols, "")
            .RowRule("Status == \"Probation\"", "#1d4ed8", "", italic: true).Stripes()
            .Crosstab("Gender by department", new CrossTabSpec { RowField = "Department", ColumnField = "Gender", Aggregate = "count", CornerText = "Department" });
        // the group footers say nothing here: the header has the count
        foreach (var gf in b.R.Bands.Where(x => x.Type == "groupFooter")) { gf.Elements.Clear(); gf.Height = 8; }
        return b.Done();
    }

    // ── freight forwarding ──────────────────────────────────────────────────────────────────────────

    private static List<Dictionary<string, object?>> Shipments()
    {
        var rnd = new Random(17);
        string[] customers = ["Al Noor Trading", "Delta Foods", "Gulf Star Contracting", "Horizon Retail", "Nile Pharma", "Red Sea Electronics"];
        (string Mode, string[] Carriers)[] modes =
        [
            ("Sea FCL", ["Maersk", "MSC", "CMA CGM", "Hapag-Lloyd"]), ("Sea LCL", ["Consolidator X", "MSC"]),
            ("Air", ["Emirates SkyCargo", "Saudia Cargo", "Qatar Airways Cargo"]), ("Road", ["Gulf Trucking", "Desert Express"]),
        ];
        string[] origins = ["Shanghai", "Ningbo", "Jebel Ali", "Rotterdam", "Hamburg", "Mumbai", "Istanbul"];
        string[] destinations = ["Jeddah", "Dammam", "Riyadh", "Alexandria", "Sokhna", "Jebel Ali"];
        string[] statuses = ["Booked", "In transit", "In transit", "Arrived", "Delivered", "Delivered", "Delayed"];
        var list = new List<Dictionary<string, object?>>();
        for (var i = 0; i < 30; i++)
        {
            var (mode, carriers) = Pick(rnd, modes);
            var import = rnd.Next(3) > 0;
            var origin = mode == "Road" ? Pick(rnd, new[] { "Jebel Ali", "Dammam", "Amman" }) : Pick(rnd, origins);
            var dest = Pick(rnd, destinations);
            if (dest == origin) dest = "Jeddah";
            var etd = rnd.Next(-40, 10);
            var transit = mode switch { "Air" => 2, "Road" => 4, _ => 18 + rnd.Next(14) };
            var teu = mode == "Sea FCL" ? (rnd.Next(3) + 1) * (rnd.Next(2) + 1) : 0;
            var weight = mode switch { "Air" => 150 + rnd.Next(2500), "Sea LCL" => 500 + rnd.Next(6000), "Road" => 4000 + rnd.Next(18000), _ => teu * (8000 + rnd.Next(12000)) };
            var revenue = R2(mode switch { "Air" => weight * (3.2 + rnd.NextDouble()), "Sea FCL" => teu * (1400 + rnd.Next(900)), "Sea LCL" => 350 + weight * 0.18, _ => 900 + weight * 0.08 });
            var cost = R2(revenue * (0.72 + rnd.NextDouble() * 0.34));
            list.Add(new()
            {
                ["JobNo"] = $"FWD-26-{1100 + i}", ["Mode"] = mode, ["Direction"] = import ? "Import" : "Export", ["Customer"] = Pick(rnd, customers),
                ["Origin"] = origin, ["Destination"] = dest, ["Lane"] = $"{origin} → {dest}", ["Carrier"] = Pick(rnd, carriers),
                ["ETD"] = D(etd), ["ETA"] = D(etd + transit), ["Packages"] = 5 + rnd.Next(400), ["Weight"] = weight, ["Volume"] = R2(weight / (mode == "Air" ? 167.0 : 320.0)),
                ["TEU"] = teu, ["Status"] = Pick(rnd, statuses), ["Revenue"] = revenue, ["Cost"] = cost, ["Profit"] = R2(revenue - cost),
            });
        }
        return list;
    }

    private static readonly string[] ShipmentFields = ["JobNo", "Mode", "Direction", "Customer", "Origin", "Destination", "Carrier", "ETD", "ETA", "Packages", "Weight", "Volume", "TEU", "Status"];

    private static object Only(Dictionary<string, object?> row, IEnumerable<string> keys) => keys.ToDictionary(k => k, k => row[k]);

    private static ReportDefinition ShipmentRegister()
    {
        var b = Builder(Forwarding, "Shipment Register", landscape: true)
            .Data(Shipments().Select(s => Only(s, ShipmentFields)))
            .Title("Shipment Register", "All jobs by transport mode")
            .Kpis(("Shipments", "count()", "number"), ("TEU", "sum(TEU)", "number"), ("Gross weight (kg)", "sum(Weight)", "number"), ("Delayed", "sum(iif(Status == \"Delayed\", 1, 0))", "number"));
        var cols = b.Columns(Text("Job", "JobNo", 1.1), Text("Dir.", "Direction", 0.7), Text("Customer", "Customer", 1.7), Text("Origin", "Origin", 1.2), Text("Destination", "Destination", 1.2),
            Text("Carrier", "Carrier", 1.5), Date("ETD", "ETD", 1), Date("ETA", "ETA", 1), Num("Pkgs", "Packages", 0.7, 0), Num("Weight kg", "Weight", 1, 0), Num("TEU", "TEU", 0.6, 0), Text("Status", "Status", 1));
        b.Sort("ETD").Group("Mode", "{Mode}", cols, "{count()} shipments")
            .RowRule("Status == \"Delayed\"", "#b91c1c", "#fdecec", bold: true)
            .RowRule("Status == \"Delivered\"", "#15803d")
            .Stripes().GrandTotal(cols, "All shipments");
        return b.Done();
    }

    private static ReportDefinition JobProfitability()
    {
        var b = Builder(Forwarding, "Job Profitability")
            .Data(Shipments().Select(s => Only(s, ["JobNo", "Customer", "Mode", "Lane", "ETD", "Revenue", "Cost", "Profit"])))
            .Title("Job Profitability", "Revenue, cost and margin per job and customer")
            .Kpis(("Revenue", "sum(Revenue)", "currency"), ("Cost", "sum(Cost)", "currency"), ("Gross profit", "sum(Profit)", "currency"), ("Margin", "sum(Profit) / sum(Revenue)", "percent"))
            .Chart(new ChartSpec { Type = "bar", Title = "Profit by customer", CategoryField = "Customer", ValueFields = ["Revenue", "Profit"], Aggregate = "sum", Sort = "valueDesc", ShowLegend = true, ValueFormat = new FormatSpec { Kind = "number", Decimals = 0 } }, height: 210);
        var cols = b.Columns(Text("Job", "JobNo", 1.1), Text("Mode", "Mode", 0.9), Text("Lane", "Lane", 2.2), Date("ETD", "ETD", 0.9), Money("Revenue", "Revenue"), Money("Cost", "Cost"), Money("Profit", "Profit"),
            Pct("Margin", "Profit / Revenue", "sum(Profit) / sum(Revenue)"));
        b.Sort("ETD").Group("Customer", "{Customer}", cols, "{count()} jobs")
            .RowRule("Profit < 0", "#b91c1c", "#fdecec", bold: true).Stripes()
            .GrandTotal(cols, "Total");
        return b.Done();
    }

    private static ReportDefinition TradeLanes()
    {
        var b = Builder(Forwarding, "Trade Lanes & Volumes")
            .Data(Shipments().Select(s => Only(s, ["JobNo", "Customer", "Mode", "Lane", "Origin", "Destination", "ETD", "Weight", "Volume", "TEU", "Revenue"])))
            .Title("Trade Lanes & Volumes", "Where the cargo moves, and for whom")
            .Kpis(("Lanes", "distinctcount(Lane)", "number"), ("Shipments", "count()", "number"), ("Volume (CBM)", "sum(Volume)", "number"), ("TEU", "sum(TEU)", "number"))
            .Chart(new ChartSpec { Type = "hbar", Title = "Revenue by customer", CategoryField = "Customer", ValueFields = ["Revenue"], Aggregate = "sum", Sort = "valueDesc", ShowValues = true, ShowLegend = false, ValueFormat = new FormatSpec { Kind = "number", Decimals = 0 } }, height: 190);
        var cols = b.Columns(Text("Job", "JobNo", 1.1), Text("Customer", "Customer", 2), Text("Mode", "Mode", 0.9), Date("ETD", "ETD", 0.9), Num("Weight kg", "Weight", 1, 0), Num("CBM", "Volume", 0.8), Num("TEU", "TEU", 0.6, 0), Money("Revenue", "Revenue"));
        b.Sort("ETD").Group("Lane", "{Lane}", cols, "{count()} shipments on this lane").Stripes().GrandTotal(cols, "All lanes")
            .Crosstab("Shipments per lane and mode", new CrossTabSpec { RowField = "Lane", ColumnField = "Mode", Aggregate = "count", CornerText = "Lane" });
        return b.Done();
    }

    // ── shipping agency ─────────────────────────────────────────────────────────────────────────────

    private static ReportDefinition PortCalls()
    {
        var rnd = new Random(29);
        (string Line, string[] Vessels)[] principals =
        [
            ("Maersk Line", ["Maersk Edinburgh", "Maersk Kensington", "Sealand Michigan"]), ("MSC", ["MSC Aurora", "MSC Gulsun", "MSC Tina"]),
            ("CMA CGM", ["CMA CGM Jacques Saade", "CMA CGM Tage"]), ("Hapag-Lloyd", ["Berlin Express", "Al Murabba"]),
        ];
        string[] ports = ["Jeddah Islamic Port", "King Abdulaziz Port Dammam", "Port of Sokhna", "Jebel Ali"];
        var rows = new List<object>();
        foreach (var (line, vessels) in principals)
            foreach (var v in vessels)
                for (var i = 0; i < 1 + rnd.Next(2); i++)
                {
                    var eta = rnd.Next(-20, 12);
                    var arrived = eta <= 0;
                    var sailed = eta < -3;
                    var status = sailed ? "Sailed" : arrived ? (rnd.Next(4) == 0 ? "At anchorage" : "At berth") : "Expected";
                    var disch = status is "Expected" or "At anchorage" ? 0 : 300 + rnd.Next(1800);
                    rows.Add(new
                    {
                        Principal = line, Vessel = v, Voyage = $"{rnd.Next(100, 999)}{(char)('A' + rnd.Next(4))}", Port = Pick(rnd, ports), Berth = status is "Expected" or "At anchorage" ? "" : $"B{rnd.Next(1, 40)}",
                        ETA = D(eta), ATA = arrived ? D(eta + rnd.Next(0, 2)) : null, ATD = sailed ? D(eta + 2 + rnd.Next(0, 2)) : null, Status = status,
                        Discharge = disch, Load = disch == 0 ? 0 : 200 + rnd.Next(1500), AgencyFee = R2(1800 + rnd.Next(2200)),
                    });
                }
        var b = Builder(ShippingAgency, "Vessel Port Calls", landscape: true)
            .Data(rows)
            .Title("Vessel Port Calls", "Calls handled per principal, with cargo moves and agency fees")
            .Kpis(("Port calls", "count()", "number"), ("Container moves", "sum(Discharge + Load)", "number"), ("At berth now", "sum(iif(Status == \"At berth\", 1, 0))", "number"), ("Agency fees", "sum(AgencyFee)", "currency"));
        var cols = b.Columns(Text("Vessel", "Vessel", 1.8), Text("Voyage", "Voyage", 0.8), Text("Port", "Port", 1.9), Text("Berth", "Berth", 0.6), Date("ETA", "ETA", 0.9), Date("ATA", "ATA", 0.9), Date("ATD", "ATD", 0.9),
            Text("Status", "Status", 1), Num("Disch.", "Discharge", 0.8, 0), Num("Load", "Load", 0.8, 0), Num("Moves", "Discharge + Load", 0.8, 0), Money("Agency fee", "AgencyFee", 1));
        b.Sort("ETA").Group("Principal", "{Principal}", cols, "{count()} calls")
            .RowRule("Status == \"At anchorage\"", "#b45309", "#fff4e0", bold: true)
            .RowRule("Status == \"Expected\"", "#1d4ed8", "", italic: true)
            .Stripes().GrandTotal(cols, "All principals");
        return b.Done();
    }

    private static ReportDefinition DisbursementAccount()
    {
        (int Section, string Name, string Item, string Basis, double Proforma, double Final)[] lines =
        [
            (1, "Port charges", "Port dues", "GRT 54,300 × 0.042", 2280.60, 2280.60), (1, "Port charges", "Light dues", "Per call", 640, 640),
            (1, "Port charges", "Berth hire", "LOA 294 m × 36 h", 3175.20, 3528.00), (1, "Port charges", "Harbour cleaning fee", "Per call", 210, 210),
            (2, "Marine services", "Pilotage in", "Per movement", 1850, 1850), (2, "Marine services", "Pilotage out", "Per movement", 1850, 1850),
            (2, "Marine services", "Towage (2 tugs in / 2 out)", "4 × 1.5 h", 6400, 7200), (2, "Marine services", "Mooring / unmooring", "2 operations", 980, 980),
            (3, "Cargo & terminal", "Garbage removal", "2 m³", 300, 420), (3, "Cargo & terminal", "Fresh water", "120 t", 720, 690),
            (3, "Cargo & terminal", "Launch hire", "4 trips", 600, 900), (3, "Cargo & terminal", "Customs clearance & documents", "Per call", 450, 450),
            (4, "Agency", "Agency fee", "Tariff, vessel GRT", 2750, 2750), (4, "Agency", "Communication & sundries", "Lump sum", 250, 310),
            (4, "Agency", "Bank charges", "Remittance", 60, 75),
        ];
        // the data carries its own names in Arabic and French (Item_ar, Item_fr…): lang(Item, Item_ar, Item_fr) prints the one of the chosen language
        var names = new Dictionary<string, (string Ar, string Fr)>
        {
            ["Port charges"] = ("رسوم الميناء", "Frais portuaires"), ["Marine services"] = ("الخدمات البحرية", "Services maritimes"),
            ["Cargo & terminal"] = ("البضائع والمحطة", "Marchandise et terminal"), ["Agency"] = ("الوكالة", "Agence"),
            ["Port dues"] = ("رسوم الميناء", "Droits de port"), ["Light dues"] = ("رسوم المنارات", "Droits de phare"),
            ["Berth hire"] = ("أجرة الرصيف", "Droits de quai"), ["Harbour cleaning fee"] = ("رسوم نظافة الميناء", "Frais de nettoyage du port"),
            ["Pilotage in"] = ("الإرشاد عند الدخول", "Pilotage à l'entrée"), ["Pilotage out"] = ("الإرشاد عند الخروج", "Pilotage à la sortie"),
            ["Towage (2 tugs in / 2 out)"] = ("القطر (قاطرتان دخولاً / قاطرتان خروجاً)", "Remorquage (2 remorqueurs entrée / 2 sortie)"),
            ["Mooring / unmooring"] = ("الربط / الفك", "Amarrage / désamarrage"), ["Garbage removal"] = ("إزالة النفايات", "Enlèvement des déchets"),
            ["Fresh water"] = ("المياه العذبة", "Eau douce"), ["Launch hire"] = ("أجرة اللنش", "Location de vedette"),
            ["Customs clearance & documents"] = ("التخليص الجمركي والمستندات", "Dédouanement et documents"), ["Agency fee"] = ("أتعاب الوكالة", "Honoraires d'agence"),
            ["Communication & sundries"] = ("الاتصالات والنثريات", "Communications et divers"), ["Bank charges"] = ("الرسوم البنكية", "Frais bancaires"),
        };
        var rows = lines.Select(l => (object)new
        {
            l.Section, Category = l.Name, Category_ar = names[l.Name].Ar, Category_fr = names[l.Name].Fr,
            l.Item, Item_ar = names[l.Item].Ar, Item_fr = names[l.Item].Fr, l.Basis, l.Proforma, l.Final,
        });
        var call = new Dictionary<string, object?>
        {
            ["call"] = new Dictionary<string, object?>
            {
                ["DANo"] = "FDA-JED-26-0417", ["Vessel"] = "MSC Aurora", ["Voyage"] = "614E", ["Principal"] = "MSC Mediterranean Shipping Co.",
                ["Port"] = "Jeddah Islamic Port", ["Berth"] = "B32", ["Arrived"] = D(3), ["Sailed"] = D(5), ["GRT"] = 54300, ["FundsReceived"] = 22000,
            },
        };
        var b = Builder(ShippingAgency, "Disbursement Account")
            .Data(rows, call)
            .Title("Final Disbursement Account", "{root.call.DANo}")
            .InfoBox(("Vessel", "{root.call.Vessel}"), ("Voyage", "{root.call.Voyage}"), ("Principal", "{root.call.Principal}"),
                ("Port / berth", "{root.call.Port} / {root.call.Berth}"), ("Arrived – sailed", "{formatdate(root.call.Arrived, \"dd MMM yyyy\")} – {formatdate(root.call.Sailed, \"dd MMM yyyy\")}"), ("GRT", "{format(root.call.GRT, \"number\", 0)}"))
            .Kpis(("Proforma", "sum(Proforma)", "currency"), ("Final", "sum(Final)", "currency"), ("Variance", "sum(Final) - sum(Proforma)", "currency"), ("Balance due", "sum(Final) - root.call.FundsReceived", "currency"));
        var cols = b.Columns(Text("Item", "lang(Item, Item_ar, Item_fr)", 2.4), Text("Basis", "Basis", 2), Money("Proforma", "Proforma"), Money("Final", "Final"), Money("Variance", "Final - Proforma"));
        b.Sort("Section").Group("Section", "{Section}. {lang(Category, Category_ar, Category_fr)}", cols, "Subtotal {lang(Category, Category_ar, Category_fr)}")
            .RowRule("Final - Proforma > 0", "#b91c1c").Stripes()
            .GrandTotal(cols, "Total disbursements")
            .FooterNote("Funds received in advance: {format(root.call.FundsReceived, \"currency\", 2)}   ·   Balance due to the agent: {format(sum(Final) - root.call.FundsReceived, \"currency\", 2)}", TemplateBuilder.Ink, true)
            .FooterNote("Supporting invoices are attached. Please remit the balance within 15 days quoting the DA number.");
        var rf = b.Band("reportFooter");
        rf.Elements.AddRange([
            TemplateBuilder.E("text", 0, rf.Height + 24, 300, 20, "For the agent: ______________________", e => e.Style.Color = TemplateBuilder.Muted),
            TemplateBuilder.E("text", 400, rf.Height + 24, 318, 20, "Master / principal: ______________________", e => e.Style.Color = TemplateBuilder.Muted),
        ]);
        rf.Height += 50;
        var r = b.Done();
        // printed in English, Arabic (mirrored, right to left) or French: the Language parameter chooses
        const string funds = "{format(root.call.FundsReceived, \"currency\", 2)}", due = "{format(sum(Final) - root.call.FundsReceived, \"currency\", 2)}";
        AddLanguages(r, ("fr", "Français"),
            ("Disbursement Account", "حساب المصروفات", "Compte de débours"),
            ("Final Disbursement Account", "حساب المصروفات النهائي", "Compte de débours définitif"),
            ("Printed {Today}", "طُبع في {Today}", "Imprimé le {Today}"),
            ("VESSEL", "السفينة", "NAVIRE"), ("VOYAGE", "الرحلة", "VOYAGE"), ("PRINCIPAL", "الموكِّل", "MANDANT"),
            ("PORT / BERTH", "الميناء / الرصيف", "PORT / POSTE"), ("ARRIVED – SAILED", "الوصول – المغادرة", "ARRIVÉE – DÉPART"),
            ("GRT", "الحمولة الإجمالية", "JAUGE BRUTE"), ("PROFORMA", "التقديري", "PROFORMA"), ("FINAL", "النهائي", "DÉFINITIF"),
            ("VARIANCE", "الفرق", "ÉCART"), ("BALANCE DUE", "الرصيد المستحق", "SOLDE DÛ"),
            ("Item", "البند", "Poste"), ("Basis", "أساس الاحتساب", "Base de calcul"), ("Proforma", "تقديري", "Proforma"),
            ("Final", "نهائي", "Définitif"), ("Variance", "الفرق", "Écart"),
            ("Subtotal {lang(Category, Category_ar, Category_fr)}", "إجمالي {lang(Category, Category_ar, Category_fr)}", "Sous-total {lang(Category, Category_ar, Category_fr)}"),
            ("Page {PageNumber} of {TotalPages}", "صفحة {PageNumber} من {TotalPages}", "Page {PageNumber} sur {TotalPages}"),
            ("Total disbursements", "إجمالي المصروفات", "Total des débours"),
            ($"Funds received in advance: {funds}   ·   Balance due to the agent: {due}",
                $"المبالغ المستلمة مقدماً: {funds}   ·   الرصيد المستحق للوكيل: {due}",
                $"Fonds reçus d'avance : {funds}   ·   Solde dû à l'agent : {due}"),
            ("Supporting invoices are attached. Please remit the balance within 15 days quoting the DA number.",
                "الفواتير المؤيدة مرفقة. يُرجى سداد الرصيد خلال 15 يوماً مع ذكر رقم حساب المصروفات.",
                "Les factures justificatives sont jointes. Merci de régler le solde sous 15 jours en rappelant le numéro du compte."),
            ("For the agent: ______________________", "عن الوكيل: ______________________", "Pour l'agent : ______________________"),
            ("Master / principal: ______________________", "الربان / الموكِّل: ______________________", "Capitaine / mandant : ______________________"));
        return r;
    }

    /// <summary>Makes a template print in English (the design language), Arabic and a third language.</summary>
    private static void AddLanguages(ReportDefinition r, (string Code, string Name) third, params (string En, string Ar, string Third)[] texts)
    {
        r.Localization = new ReportLocalization
        {
            Languages = [new() { Code = "en", Name = "English" }, new() { Code = "ar", Name = "العربية" }, new() { Code = third.Code, Name = third.Name }],
            Texts = texts.ToDictionary(t => t.En, t => new Dictionary<string, string> { ["ar"] = t.Ar, [third.Code] = t.Third }),
        };
        MyReport.Engine.Localization.SyncParameter(r);
    }

    private static ReportDefinition CargoManifest()
    {
        var rnd = new Random(31);
        string[] shippers = ["Ningbo Textile Co.", "Shanghai Machinery Ltd", "Guangzhou Home Goods", "Yiwu Trading Corp"];
        string[] consignees = ["Al Noor Trading", "Horizon Retail", "Gulf Star Contracting", "Red Sea Electronics"];
        (string Commodity, string Pkg)[] goods = [("Garments", "Cartons"), ("Machinery parts", "Crates"), ("Furniture", "Pallets"), ("Frozen seafood", "Cartons"), ("Electronics", "Cartons")];
        string[] types = ["20GP", "40GP", "40HC", "40HC", "40RF"];
        var rows = new List<object>();
        for (var bl = 0; bl < 7; bl++)
        {
            var (commodity, pkg) = Pick(rnd, goods);
            var shipper = Pick(rnd, shippers);
            var consignee = Pick(rnd, consignees);
            for (var c = 0; c < 1 + rnd.Next(4); c++)
            {
                var type = commodity == "Frozen seafood" ? "40RF" : Pick(rnd, types[..4]);
                var weight = (type.StartsWith("20") ? 8000 : 12000) + rnd.Next(10000);
                rows.Add(new
                {
                    BLNo = $"MEDU{6100230 + bl * 17}", Shipper = shipper, Consignee = consignee, POL = "Ningbo", POD = "Jeddah",
                    ContainerNo = $"{Pick(rnd, new[] { "MSCU", "MEDU", "TGHU", "FCIU" })}{rnd.Next(1000000, 9999999)}", SizeType = type, SealNo = $"SL{rnd.Next(100000, 999999)}",
                    Packages = 100 + rnd.Next(1200), PackageType = pkg, Commodity = commodity, GrossWeight = weight, Volume = R2(type.StartsWith("20") ? 25 + rnd.NextDouble() * 8 : 55 + rnd.NextDouble() * 15),
                });
            }
        }
        var voyage = new Dictionary<string, object?> { ["voyage"] = new Dictionary<string, object?> { ["Vessel"] = "MSC Aurora", ["Voyage"] = "614E", ["POL"] = "Ningbo, China", ["POD"] = "Jeddah, Saudi Arabia", ["Sailed"] = D(-19) } };
        var b = Builder(ShippingAgency, "Cargo Manifest", landscape: true)
            .Data(rows, voyage)
            .Title("Cargo Manifest", "Containers per bill of lading")
            .InfoBox(("Vessel / voyage", "{root.voyage.Vessel} / {root.voyage.Voyage}"), ("Port of loading", "{root.voyage.POL}"), ("Port of discharge", "{root.voyage.POD}"),
                ("Sailed", "{formatdate(root.voyage.Sailed, \"dd MMM yyyy\")}"), ("Bills of lading", "{distinctcount(BLNo)}"), ("TEU", "{sum(iif(startswith(SizeType, \"20\"), 1, 2))}"));
        var cols = b.Columns(Text("Container", "ContainerNo", 1.3), Text("Type", "SizeType", 0.7), Text("Seal", "SealNo", 1), Num("Pkgs", "Packages", 0.7, 0), Text("Package", "PackageType", 0.9),
            Text("Commodity", "Commodity", 1.8), Num("Gross kg", "GrossWeight", 1, 0), Num("CBM", "Volume", 0.8));
        b.Sort("ContainerNo").Group("BLNo", "B/L {BLNo}  ·  Shipper: {Shipper}  ·  Consignee: {Consignee}", cols, "{count()} containers")
            .RowRule("contains(SizeType, \"RF\")", "#1d4ed8", "#eaf1ff", bold: true).Stripes()
            .GrandTotal(cols, "Manifest total · {count()} containers");
        return b.Done();
    }

    private static ReportDefinition DemurrageDetention()
    {
        var rnd = new Random(37);
        string[] customers = ["Al Noor Trading", "Delta Foods", "Horizon Retail", "Red Sea Electronics"];
        var rows = new List<object>();
        foreach (var c in customers)
            for (var i = 0; i < 3 + rnd.Next(4); i++)
            {
                var type = Pick(rnd, new[] { "20GP", "40HC", "40HC", "40RF" });
                var discharged = -rnd.Next(10, 45);
                var gateOut = discharged + rnd.Next(1, 9);
                var returned = rnd.Next(5) == 0 ? (int?)null : gateOut + rnd.Next(3, 25);
                var used = (returned ?? 0) - discharged;
                if (returned == null) used = -discharged;
                rows.Add(new
                {
                    Customer = c, BLNo = $"MEDU{6200100 + rnd.Next(900)}", ContainerNo = $"MSCU{rnd.Next(1000000, 9999999)}", SizeType = type,
                    Discharged = D(discharged), GateOut = D(gateOut), Returned = returned is { } r ? D(r) : "Still out", FreeDays = type == "40RF" ? 7 : 14,
                    DaysUsed = used, Rate = type switch { "20GP" => 25.0, "40RF" => 90.0, _ => 45.0 },
                });
            }
        var b = Builder(ShippingAgency, "Demurrage & Detention", landscape: true)
            .Data(rows)
            .Title("Demurrage & Detention", "Container days used against free time")
            .Kpis(("Containers", "count()", "number"), ("Over free time", "sum(iif(DaysUsed > FreeDays, 1, 0))", "number"),
                ("Chargeable days", "sum(max(DaysUsed - FreeDays, 0))", "number"), ("D&D amount", "sum(max(DaysUsed - FreeDays, 0) * Rate)", "currency"));
        var cols = b.Columns(Text("Container", "ContainerNo", 1.3), Text("Type", "SizeType", 0.6), Text("B/L", "BLNo", 1.2), Date("Discharged", "Discharged", 1), Date("Gate out", "GateOut", 1),
            Date("Returned", "Returned", 1), Num("Free", "FreeDays", 0.6, 0, false), Num("Used", "DaysUsed", 0.6, 0, false), Num("Charge days", "max(DaysUsed - FreeDays, 0)", 0.8, 0),
            Money("Rate/day", "Rate", 0.8, total: false), Money("Amount", "max(DaysUsed - FreeDays, 0) * Rate", 1.1));
        b.Sort("Discharged").Group("Customer", "{Customer}", cols, "{count()} containers")
            .RowRule("Returned == \"Still out\"", "#b45309", "#fff4e0", bold: true)
            .RowRule("DaysUsed > FreeDays", "#b91c1c")
            .Stripes().GrandTotal(cols, "Total demurrage & detention");
        return b.Done();
    }
}
