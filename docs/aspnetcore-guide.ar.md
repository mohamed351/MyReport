# دليل استخدام MyReport مع ASP.NET Core MVC و Angular و React

هذا الدليل يشرح خطوة بخطوة كيف تستخدم مكتبة **MyReport.AspNetCore** (ملف DLL / حزمة NuGet) في مشروع
**ASP.NET Core 8 أو 9**، وكيف تعرض التقارير من نفس السيرفر في:

- صفحات **MVC / Razor Pages** (عن طريق Tag Helper)
- تطبيقات **Angular** و **React** (عن طريق الـ API)
- أي صفحة **HTML** عادية

> النسخة الإنجليزية الكاملة بكل التفاصيل: [integration.md](integration.md).

## المحتويات

1. [الفكرة باختصار](#1-الفكرة-باختصار)
2. [الملفات التي ستحصل عليها](#2-الملفات-التي-ستحصل-عليها)
3. [إضافة المكتبة لمشروعك](#3-إضافة-المكتبة-لمشروعك)
4. [الإعداد في Program.cs](#4-الإعداد-في-programcs)
5. [مجلد التقارير](#5-مجلد-التقارير)
6. [الاتصال بقاعدة البيانات](#6-الاتصال-بقاعدة-البيانات)
7. [مصادر البيانات: SQL و Stored Procedure و JSON](#7-مصادر-البيانات-sql-و-stored-procedure-و-json)
8. [المعاملات (Parameters)](#8-المعاملات-parameters)
9. [الاستخدام في MVC](#9-الاستخدام-في-mvc)
10. [الـ API (للاستخدام من أي تطبيق)](#10-الـ-api-للاستخدام-من-أي-تطبيق)
11. [الاستخدام في Angular](#11-الاستخدام-في-angular)
12. [الاستخدام في React](#12-الاستخدام-في-react)
13. [Angular / React على سيرفر مختلف (CORS)](#13-angular--react-على-سيرفر-مختلف-cors)
14. [تسجيل الدخول والصلاحيات](#14-تسجيل-الدخول-والصلاحيات)
15. [استخدام المحرك من الكود (Controller)](#15-استخدام-المحرك-من-الكود-controller)
16. [التصدير والطباعة و PDF](#16-التصدير-والطباعة-و-pdf)
17. [النشر على السيرفر (Publish / IIS)](#17-النشر-على-السيرفر-publish--iis)
18. [حل المشاكل الشائعة](#18-حل-المشاكل-الشائعة)
19. [بناء الحزم بنفسك](#19-بناء-الحزم-بنفسك)

---

## 1. الفكرة باختصار

```
 المصمم (ويب أو ويندوز)          مشروع ASP.NET Core الخاص بك                 المتصفح (MVC / Angular / React)
 ─────────────────────          ──────────────────────────────              ─────────────────────────────────
 Sales.report.json  ─────────►  Reports/Sales.report.json                   <myreport-viewer server="/myreport"
   التصميم + المعاملات           builder.Services.AddMyReport(…)                path="Sales.report.json">
   + مصدر البيانات               app.MapMyReport("/myreport")
                                  │
                                  ├─ ينفّذ الـ SQL أو الـ Stored Procedure  ◄──── POST /myreport/data
                                  │  بالـ Connection String الموجود على السيرفر     { report, parameters }
                                  └─ يرجّع التصميم + البيانات (JSON)       ────►  يرسم الصفحات، يطبع، يصدّر
```

- **ملف التقرير** (`.report.json`) تصممه بالمصمم (الويب أو برنامج الويندوز). فيه شكل التقرير والمعاملات ومصدر
  البيانات، وفيه **اسم** الاتصال (`connectionName`) وليس الباسورد.
- **السيرفر** (المكتبة) يقرأ التقرير، ينفّذ الاستعلام على قاعدة البيانات، ويرجع البيانات للمتصفح.
- **المتصفح لا يرى أبداً** نص الـ SQL ولا الـ Connection String ولا الباسورد.
- **العارض (Viewer)** واحد في كل الحالات: نفس الـ Web Component يعمل داخل MVC و Angular و React.

## 2. الملفات التي ستحصل عليها

بعد البناء (القسم 19) تجد في مجلد `dist`:

| الملف | الاستخدام |
|---|---|
| `dist/nuget/MyReport.AspNetCore.1.0.0.nupkg` | المكتبة الرئيسية للسيرفر: `MyReport.AspNetCore.dll` (لـ net8.0 و net9.0). فيها الـ API والـ Tag Helper، وملف العارض `viewer.js` مدمج داخلها. |
| `dist/nuget/MyReport.Core.1.0.0.nupkg` | محرك التقارير: `MyReport.Core.dll` (قراءة التقرير، المعادلات، تحميل البيانات من SQL Server و PostgreSQL و JSON و OData). يُضاف تلقائياً مع الحزمة السابقة. |
| `dist/angular/angular-my-report-0.2.0.tgz` | مكوّن Angular. |
| `dist/react/react-my-report-0.2.0.tgz` | مكوّن React. |
| `dist/elements/elements-my-report-0.2.0.tgz` | الـ Web Component (يحتاجه React، ويصلح لأي إطار عمل). |

> لماذا حزمة NuGet وليس ملف DLL فقط؟ لأن `MyReport.Core.dll` يعتمد على مكتبات أخرى
> (`Microsoft.Data.SqlClient` و `Npgsql` و `QRCoder`). حزمة NuGet تجلبها تلقائياً. لو أضفت الـ DLL يدوياً
> يجب أن تضيف هذه المكتبات بنفسك.

## 3. إضافة المكتبة لمشروعك

### الطريقة 1 (المفضّلة): مجلد NuGet محلي

1. انسخ ملفي `.nupkg` إلى مجلد، مثلاً `C:\Packages\MyReport` (أو مجلد مشترك على الشبكة لفريقك).
2. في مجلد مشروعك (بجانب ملف `.csproj` أو `.sln`) أنشئ ملفاً اسمه `nuget.config`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <add key="myreport-local" value="C:\Packages\MyReport" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
```

3. أضف الحزمة:

```bash
dotnet add package MyReport.AspNetCore --version 1.0.0
```

أو من Visual Studio: **Manage NuGet Packages** › اختر المصدر `myreport-local` › ابحث عن `MyReport.AspNetCore` › Install.

### الطريقة 2: إضافة المشروع نفسه (لو الكود عندك في نفس الـ Solution)

```xml
<ItemGroup>
  <ProjectReference Include="..\MyReportEnginne\server\MyReport.AspNetCore\MyReport.AspNetCore.csproj" />
</ItemGroup>
```

### الطريقة 3: ملفات DLL مباشرة (غير مفضّلة)

انسخ `MyReport.AspNetCore.dll` و `MyReport.Core.dll` إلى مجلد `libs` في مشروعك، ثم:

```xml
<ItemGroup>
  <Reference Include="MyReport.AspNetCore"><HintPath>libs\MyReport.AspNetCore.dll</HintPath></Reference>
  <Reference Include="MyReport.Core"><HintPath>libs\MyReport.Core.dll</HintPath></Reference>
  <!-- المكتبات التي يحتاجها المحرك -->
  <PackageReference Include="Microsoft.Data.SqlClient" Version="5.2.2" />
  <PackageReference Include="Npgsql" Version="8.0.6" />
  <PackageReference Include="QRCoder" Version="1.6.0" />
  <PackageReference Include="System.Security.Cryptography.ProtectedData" Version="8.0.0" />
</ItemGroup>
```

## 4. الإعداد في Program.cs

مثال كامل لمشروع MVC:

```csharp
using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();

// 1) تسجيل محرك التقارير
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";   // مجلد ملفات .report.json داخل المشروع
    o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
});

var app = builder.Build();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// 2) تشغيل سيرفر التقارير (الـ API) على المسار /myreport
app.MapMyReport("/myreport");    // أضف .RequireAuthorization() لو التقارير للمستخدمين المسجّلين فقط

app.MapDefaultControllerRoute();
app.Run();
```

هذا كل شيء. الآن عندك:

- API على `/myreport/...` (القسم 10)
- صفحة عرض جاهزة لأي تقرير: `/myreport/view/Sales.report.json`
- ملف العارض: `/myreport/viewer.js`

### الإعدادات المتاحة

| الإعداد | القيمة الافتراضية | الوظيفة |
|---|---|---|
| `ReportsPath` | `"Reports"` | مجلد التقارير (نسبي لمجلد المشروع، أو مسار كامل). |
| `AddSqlServer(name, cs)` / `AddPostgreSql(name, cs)` | | تسجيل اتصال باسم (القسم 6). |
| `UseConfigurationConnectionStrings` | `true` | البحث عن اسم الاتصال أيضاً في `ConnectionStrings` في `appsettings.json`. |
| `DefaultConnection` | `null` | الاتصال المستخدم للتقارير التي لا تحدد اتصالاً. |
| `AllowClientConnectionNames` | `true` | يسمح للمتصفح باختيار اتصال **بالاسم** (`connection="Northwind"`). |
| `AllowClientConnectionStrings` | `false` | يسمح للمتصفح بإرسال Connection String كامل. **اتركه مغلقاً** على الإنترنت. |
| `AllowClientReportPaths` | `true` | يسمح للمتصفح بفتح أي تقرير بالمسار. `false` = التقرير يُفتح فقط من صفحة سيرفر (توكن). |
| `MaxRows` | `100000` | أقصى عدد صفوف للتقرير. |
| `CommandTimeout` | `0` | مهلة الاستعلام بالثواني (`0` = 60 ثانية). |
| `TokenLifetime` | 8 ساعات | مدة صلاحية التوكن الذي يصنعه الـ Tag Helper. |
| `ExposeDataSource` | `false` | إرسال مصدر البيانات للمتصفح. **اتركه مغلقاً**. |
| `OnRunning` | `null` | كود يعمل قبل كل تقرير: صلاحيات، فرض قيم معاملات، اختيار الاتصال (القسم 14). |

## 5. مجلد التقارير

1. أنشئ مجلد `Reports` داخل المشروع وضع فيه ملفات `.report.json` (يمكن عمل مجلدات فرعية: `Sales/Orders.report.json`).
2. أضف هذا في ملف `.csproj` حتى يُنسخ المجلد عند النشر:

```xml
<ItemGroup>
  <Content Update="Reports\**" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

ملفات JSON التي يقرأ منها التقرير بيانات (مثل `data/orders.json`) توضع بجانب التقرير، ومساراتها نسبية لمجلده.

> تريد حفظ التقارير في قاعدة البيانات بدلاً من الملفات؟ اكتب كلاساً يطبّق `IReportStore` وسجّله قبل `AddMyReport`
> (مثال كامل في [integration.md، القسم 12](integration.md#12-where-reports-are-stored)).

## 6. الاتصال بقاعدة البيانات

ضع الـ Connection String في `appsettings.json` (أو User Secrets / متغيرات البيئة):

```json
{
  "ConnectionStrings": {
    "Northwind": "Server=.;Database=Northwind;User Id=reports;Password=***;TrustServerCertificate=true"
  }
}
```

وفي ملف التقرير ضع **اسم** الاتصال فقط:

```json
"dataSource": { "type": "sqlserver", "connectionName": "Northwind", "sql": "SELECT * FROM Orders" }
```

السيرفر يختار الاتصال بهذا الترتيب:

1. Connection String مشفّر داخل توكن (من الـ Tag Helper) أو من الكود أو من `OnRunning`
2. اسم اتصال من التوكن أو الكود أو `OnRunning` أو من العارض (`connection="Northwind"`)
3. `dataSource.connectionName` في ملف التقرير
4. `DefaultConnection`

الاسم يُبحث عنه في `o.AddSqlServer(...)` ثم في `ConnectionStrings`. لو الاسم غير موجود يرجع خطأ 400.

**PostgreSQL**:

```csharp
o.AddPostgreSql("Warehouse", "Host=db;Database=warehouse;Username=reports;Password=***");
```

**أكثر من عميل (Multi-tenant)**: اختر قاعدة البيانات لكل مستخدم:

```csharp
o.OnRunning = ctx =>
{
    var tenant = ctx.User?.FindFirst("tenant")?.Value ?? throw new ReportException(403, "No tenant.");
    ctx.ConnectionString = tenants.ConnectionStringFor(tenant);
    return ValueTask.CompletedTask;
};
```

> استخدم مستخدم قاعدة بيانات **للقراءة فقط** (`SELECT`، و `EXECUTE` على إجراءات التقارير فقط).

## 7. مصادر البيانات: SQL و Stored Procedure و JSON

### استعلام SQL

```json
"dataSource": {
  "type": "sqlserver",
  "connectionName": "Northwind",
  "sql": "SELECT OrderID, OrderDate, Customer, Amount FROM Orders WHERE (@Country IS NULL OR Country = @Country)"
}
```

`@Country` هو معامل التقرير، ويُرسل كـ **SqlParameter حقيقي** (وليس نصاً داخل الاستعلام)، لذلك لا يوجد خطر
SQL Injection. القيمة الفارغة تُرسل `NULL`.

### Stored Procedure

```json
"dataSource": {
  "type": "sqlserver",
  "connectionName": "Northwind",
  "commandType": "storedProcedure",
  "procedure": "dbo.SalesByCountry"
}
```

- السيرفر يقرأ معاملات الإجراء من قاعدة البيانات، ويرسل لكل معامل قيمة **معامل التقرير الذي له نفس الاسم**
  (بدون `@`، وحالة الأحرف لا تهم).
- معامل ليس له قيمة يُترك، فتُستخدم قيمته الافتراضية في الإجراء (`@MinAmount money = 0`).
- أول Result Set هو بيانات التقرير.
- في **مصمم الويندوز**: Report › Data source › **Stored procedures…** › اختر إجراءً أو أنشئ جديداً › **Use in report**.
- **PostgreSQL**: اكتب `FUNCTION … RETURNS TABLE (…)`، لأن الـ Procedure في PostgreSQL لا ترجع صفوفاً.

### JSON و OData

التقارير من نوع `json` و `odata` تعمل أيضاً على السيرفر: السيرفر هو الذي يجلب الرابط، فمفاتيح الـ API
الموجودة في `headers` لا تصل للمتصفح.

## 8. المعاملات (Parameters)

المعاملات تُعرّف في التقرير (الاسم، النوع: `string` أو `number` أو `date` أو `boolean`، القيمة الافتراضية،
والاختيارات). يمكن إرسال قيمها من أماكن مختلفة، والأقوى في الأسفل:

| المصدر | مثال |
|---|---|
| القيمة الافتراضية في التقرير | `"defaultValue": "Egypt"` |
| العارض | `params='{"Country":"France"}'` أو ما يكتبه المستخدم في شريط المعاملات |
| الرابط | `/myreport/view/Sales.report.json?Country=France` |
| الـ Tag Helper | `asp-params='new { Country = "France" }'` |
| الكود | `new ReportRequest { Parameters = { ["Country"] = "France" } }` |
| **قيم مقفولة** | `asp-locked-params='new { CustomerId = 42 }'` (المستخدم لا يستطيع تغييرها) |
| **`OnRunning`** | `ctx.Parameters["TenantId"] = ...` |

استخدم **القيم المقفولة** أو `OnRunning` لأي شيء يحدد **ما يُسمح للمستخدم برؤيته** (العميل، الفرع، الشركة).
لا تعتمد على قيمة يرسلها المتصفح لهذا الغرض.

## 9. الاستخدام في MVC

### الخطوة 1: تفعيل الـ Tag Helper

في `Views/_ViewImports.cshtml`:

```cshtml
@using MyReport.AspNetCore
@addTagHelper *, MyReport.AspNetCore
```

### الخطوة 2: عرض التقرير في أي View

```cshtml
<myreport-viewer asp-report="Sales.report.json"
                 asp-connection="Northwind"
                 asp-params='new { Country = "Egypt", From = DateTime.Today.AddMonths(-1) }'
                 asp-locked-params='new { CustomerId = Model.CustomerId }'
                 asp-height="calc(100vh - 120px)" />
```

| الخاصية | الوظيفة |
|---|---|
| `asp-report` | مسار التقرير داخل مجلد التقارير (مطلوب). |
| `asp-connection` | اسم الاتصال. |
| `asp-connection-string` | Connection String كامل، **يُشفّر داخل التوكن** ولا يظهر في الصفحة. |
| `asp-provider` | `sqlserver` أو `postgres` (مع `asp-connection-string`). |
| `asp-params` | القيم الابتدائية للمعاملات (المستخدم يستطيع تغييرها). |
| `asp-locked-params` | قيم مقفولة (مشفّرة في التوكن). |
| `asp-height` | ارتفاع العارض (الافتراضي `800px`). |
| `asp-server` | رابط سيرفر التقارير لو كان في تطبيق آخر. |

الـ Tag Helper يكتب `<myreport-viewer>` ومعه **توكن مشفّر** (ASP.NET Core Data Protection) فيه اسم التقرير والاتصال
والقيم المقفولة. المتصفح يحمل التوكن لكن لا يستطيع قراءته ولا تعديله، وينتهي بعد `TokenLifetime`. ويضيف ملف
العارض `viewer.js` تلقائياً (مرة واحدة في الصفحة)، فلا تحتاج npm في مشروع MVC.

### بديل: Html Helper

```cshtml
@Html.MyReportViewer("Sales.report.json", connection: "Northwind", parameters: new { Country = "Egypt" })

@Html.MyReportViewer(new MyReportViewerOptions
{
    Report = "Invoice.report.json",
    ConnectionString = tenant.ConnectionString,   // مشفّر داخل التوكن
    LockedParameters = new { InvoiceId = Model.Id },
    Height = "100vh",
})
```

### تقرير HTML من السيرفر (بدون JavaScript)

```cshtml
@await Html.MyReportHtmlAsync(new ReportRequest { ReportPath = "Sales.report.json", ConnectionName = "Northwind" })
```

مفيد للإيميلات، أو الصفحات التي يجب أن تعمل بدون JavaScript، أو الطباعة المباشرة.

### روابط جاهزة

| الرابط | يعرض |
|---|---|
| `/myreport/view/Sales.report.json?Country=Egypt` | صفحة عارض كاملة (رابط ترسله لأي شخص). |
| `/myreport/render/Sales.report.json?Country=Egypt&print=1` | التقرير HTML من السيرفر، ويفتح نافذة الطباعة. |
| `/myreport/export/csv?report=Sales.report.json&Country=Egypt` | البيانات CSV (تفتح في Excel). |

## 10. الـ API (للاستخدام من أي تطبيق)

كل المسارات تحت المسار الذي أعطيته لـ `MapMyReport` (هنا `/myreport`):

| الطلب | الرد |
|---|---|
| `GET /myreport` | معلومات السيرفر. |
| `GET /myreport/viewer.js` | ملف العارض (Web Component). |
| `GET /myreport/reports` | قائمة التقارير ومعاملاتها. |
| `GET /myreport/reports/{path}` | تصميم التقرير (بدون مصدر البيانات). |
| `POST /myreport/data` | **التقرير + البيانات** (هذا ما يستخدمه العارض في Angular و React). |
| `GET /myreport/view/{path}?...` | صفحة عارض جاهزة. |
| `GET /myreport/render/{path}?...` | التقرير HTML من السيرفر. |
| `GET /myreport/export/{format}?report=...` | تحميل `html` أو `csv` أو `json`. |
| `POST /myreport/export/{format}` | نفس السابق مع جسم طلب مثل `/data`. |

### `POST /myreport/data`

الطلب:

```json
{
  "report": "Sales.report.json",
  "connection": "Northwind",
  "parameters": { "Country": "Egypt", "MinAmount": 100 },
  "includeDefinition": true
}
```

الرد:

```json
{
  "report": { "version": 1, "name": "Sales", "bands": [ "…" ], "dataSource": { "type": "server" } },
  "rows": [ { "OrderID": 1, "OrderDate": "2026-01-05T00:00:00", "Customer": "Cairo Foods", "Amount": 527 } ],
  "fields": [ { "name": "OrderID", "type": "number" } ],
  "parameters": { "Country": "Egypt", "MinAmount": 100 },
  "locked": {},
  "warning": null
}
```

- `report` يأتي فقط مع `"includeDefinition": true`، ولاحظ أن `dataSource` فيه `"type": "server"`: لا SQL ولا اتصال.
- بدلاً من `report` و `connection` يمكن إرسال `"token": "..."` (القسم 11).
- الأخطاء بصيغة RFC 7807: `{ "title", "status", "detail" }`، والحالات: 400 طلب خاطئ، 401 توكن غير صالح،
  403 مرفوض، 404 تقرير غير موجود، 502 فشل مصدر البيانات.

تجربة سريعة من الطرفية:

```bash
curl -X POST https://localhost:5001/myreport/data -H "Content-Type: application/json" \
     -d '{"report":"Sales.report.json","parameters":{"Country":"Egypt"},"includeDefinition":false}'
```

## 11. الاستخدام في Angular

### التثبيت

من مجلد مشروع Angular (Angular 18.1 إلى 22):

```bash
npm install C:/Packages/MyReport/angular-my-report-0.2.0.tgz
```

(بعد نشر الحزمة على npm يكفي: `npm install angular-my-report`.)

### المكوّن

```ts
import { Component, signal } from '@angular/core';
import { MyReportViewerComponent } from 'angular-my-report';

@Component({
  selector: 'app-sales-report',
  standalone: true,
  imports: [MyReportViewerComponent],
  template: `
    <myreport-viewer
      server="/myreport"
      path="Sales.report.json"
      connection="Northwind"
      [params]="{ Country: country() }"
      (loadError)="onError($event)"
      style="display:block; height: 100vh" />
  `,
})
export class SalesReportComponent {
  country = signal('Egypt');
  onError(message: string) { console.error(message); }
}
```

| الخاصية | الوظيفة |
|---|---|
| `server` | رابط سيرفر التقارير، مثل `/myreport` أو `https://api.example.com/myreport`. |
| `path` | مسار التقرير **على السيرفر**. |
| `connection` | اسم اتصال يعرفه السيرفر. |
| `token` | توكن صنعه السيرفر (لقيم مقفولة أو Connection String لكل مستخدم). |
| `params` | قيم المعاملات: كائن، أو JSON، أو `Country=Egypt&Year=2026`. |
| `headers` | هيدرز للطلب، مثل `{ Authorization: 'Bearer ' + token }`. |
| `(loaded)` / `(dataLoaded)` / `(loadError)` | أحداث: تم تحميل التقرير / البيانات / حدث خطأ. |

العارض يطلب التقرير والبيانات في طلب واحد (`POST {server}/data`)، وعندما يغيّر المستخدم المعاملات يطلب
البيانات فقط.

### أثناء التطوير: Proxy بدلاً من CORS

لو Angular يعمل على `http://localhost:4200` والـ API على `https://localhost:5001`، أسهل حل هو Proxy. أنشئ
`proxy.conf.json` بجانب `angular.json`:

```json
{
  "/myreport": { "target": "https://localhost:5001", "secure": false, "changeOrigin": true }
}
```

ثم شغّل: `ng serve --proxy-config proxy.conf.json` (أو أضفه في `angular.json` تحت `serve.options.proxyConfig`).
بهذا يبقى `server="/myreport"` كما هو في التطوير والإنتاج.

## 12. الاستخدام في React

### التثبيت

حزمة React تحتاج حزمة الـ Web Component معها:

```bash
npm install C:/Packages/MyReport/elements-my-report-0.2.0.tgz C:/Packages/MyReport/react-my-report-0.2.0.tgz
```

(بعد النشر على npm: `npm install react-my-report`.)

### المكوّن

```tsx
import { MyReportViewer } from 'react-my-report';

export function SalesReport({ token }: { token: string }) {
  return (
    <MyReportViewer
      server="/myreport"
      path="Sales.report.json"
      connection="Northwind"
      params={{ Country: 'Egypt' }}
      headers={{ Authorization: `Bearer ${token}` }}
      onLoadError={(m) => console.error(m)}
      style={{ height: '100vh' }}
    />
  );
}
```

الخصائص نفس خصائص Angular، والأحداث: `onLoaded` و `onDataLoaded` و `onLoadError`. المكوّن يعمل مع
Next.js والـ SSR (العارض يُحمّل في المتصفح فقط).

### أثناء التطوير مع Vite: Proxy

في `vite.config.ts`:

```ts
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: { '/myreport': { target: 'https://localhost:5001', secure: false, changeOrigin: true } },
  },
});
```

### HTML عادي (أي إطار عمل)

```html
<myreport-viewer server="/myreport" path="Sales.report.json" connection="Northwind"
                 params='{"Country":"Egypt"}' style="display:block;height:100vh"></myreport-viewer>
<script src="/myreport/viewer.js"></script>   <!-- من داخل MyReport.AspNetCore.dll -->
```

### توكن من الـ API (قيم مقفولة في Angular / React)

لو تطبيق Angular أو React يحتاج قيمة لا يستطيع المستخدم تغييرها (رقم العميل مثلاً)، اصنع التوكن في السيرفر:

```csharp
app.MapGet("/api/report-token/{invoiceId:int}", (int invoiceId, ClaimsPrincipal user, IReportTokenService tokens) =>
    tokens.Create(new ReportTicket
    {
        Report = "Invoice.report.json",
        ConnectionName = "Northwind",
        LockedParameters = new() { ["InvoiceId"] = invoiceId.ToString(), ["CustomerId"] = user.FindFirst("sub")!.Value },
    })).RequireAuthorization();
```

ثم في الواجهة:

```tsx
<MyReportViewer server="/myreport" token={tokenFromApi} style={{ height: '100vh' }} />
```

```html
<!-- Angular -->
<myreport-viewer server="/myreport" [token]="tokenFromApi" style="display:block;height:100vh" />
```

## 13. Angular / React على سيرفر مختلف (CORS)

في الإنتاج، لو الواجهة على دومين والـ API على دومين آخر (مثلاً `https://app.example.com` و `https://api.example.com`):

```csharp
builder.Services.AddCors(o => o.AddPolicy("reports", p =>
    p.WithOrigins("https://app.example.com").AllowAnyHeader().WithMethods("GET", "POST")));

var app = builder.Build();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapMyReport("/myreport").RequireCors("reports");
```

وفي الواجهة: `server="https://api.example.com/myreport"`.

> `MapMyReport` يرجع `RouteGroupBuilder`، فيمكنك إضافة أي شيء عليه: `.RequireCors(...)`، `.RequireAuthorization(...)`،
> `.RequireRateLimiting(...)`.

## 14. تسجيل الدخول والصلاحيات

### المستخدم يجب أن يكون مسجّلاً

```csharp
app.MapMyReport("/myreport").RequireAuthorization();
```

- في **MVC** (Cookies): يعمل تلقائياً.
- في **Angular / React** (JWT): أرسل التوكن في `headers`: `[headers]="{ Authorization: 'Bearer ' + jwt }"`.

### صلاحيات لكل تقرير وقيم يفرضها السيرفر

```csharp
builder.Services.AddMyReport(o =>
{
    o.OnRunning = ctx =>
    {
        // تقارير المالية لفريق المالية فقط
        if (ctx.ReportPath?.StartsWith("Finance/") == true && ctx.User?.IsInRole("Finance") != true)
            ctx.Deny("تقارير المالية لفريق المالية فقط.");

        // كل مستخدم يرى بياناته فقط، مهما أرسل المتصفح
        ctx.Parameters["UserId"] = ctx.User?.FindFirst("sub")?.Value;
        return ValueTask.CompletedTask;
    };
});
```

### إغلاق أكثر

لو المستخدمون يفتحون التقارير فقط من صفحاتك (Tag Helper أو توكن من الـ API):

```csharp
o.AllowClientReportPaths = false;      // لا تقرير بدون توكن
o.AllowClientConnectionNames = false;  // المتصفح لا يختار الاتصال
```

### ملخص الأمان

- المتصفح لا يستلم SQL ولا Connection String ولا باسورد.
- المتصفح لا يستطيع إرسال تقرير خاص به ليُنفّذ: فقط التقارير الموجودة في مجلد التقارير تعمل.
- المعاملات تُرسل كـ SqlParameter: `x' OR 1=1 --` مجرد قيمة نصية.
- مسارات مثل `../appsettings.json` مرفوضة (404).
- Connection String من المتصفح مرفوض (403) ما لم تفعّل `AllowClientConnectionStrings`.
- التوكن مشفّر وموقّع وله مدة صلاحية.

## 15. استخدام المحرك من الكود (Controller)

احقن `IReportEngine` في أي Controller أو Service أو Background Job:

```csharp
using Microsoft.AspNetCore.Mvc;
using MyReport.AspNetCore;

public class InvoicesController(IReportEngine reports) : Controller
{
    // تحميل CSV
    public async Task<IActionResult> Csv(int id, CancellationToken ct)
    {
        var file = await reports.ExportAsync(new ReportRequest
        {
            ReportPath = "Invoice.report.json",
            ConnectionName = "Northwind",
            Parameters = { ["InvoiceId"] = id },
            HttpContext = HttpContext,
        }, "csv", ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    // البيانات كـ JSON لـ API خاص بك
    [HttpGet("/api/invoices/{id:int}/report-data")]
    public async Task<IActionResult> Data(int id, CancellationToken ct)
    {
        var run = await reports.RunAsync(new ReportRequest
        {
            ReportPath = "Invoice.report.json",
            Parameters = { ["InvoiceId"] = id },
            HttpContext = HttpContext,
        }, ct);
        return Ok(new { run.Definition.Name, rows = run.Rows, run.Parameters });
    }

    // HTML لإرساله بالإيميل
    public async Task<string> EmailBody(int id, CancellationToken ct) =>
        await reports.RenderHtmlAsync(new ReportRequest { ReportPath = "Invoice.report.json", Parameters = { ["InvoiceId"] = id } },
                                      new HtmlRenderOptions { ScreenChrome = false }, ct);
}
```

| الدالة | ترجع |
|---|---|
| `RunAsync(request)` | التقرير وبياناته: `Definition` و `Rows` و `Fields` و `Parameters`. |
| `RenderHtmlAsync(request, options)` | مستند HTML كامل (أو الصفحات فقط مع `FullDocument = false`). |
| `ExportAsync(request, "html" \| "csv" \| "json")` | ملف: `ReportFile(Content, ContentType, FileName)`. |
| `ForClient(definition)` | التصميم كما يراه المتصفح (بدون مصدر البيانات). |

في الكود يمكنك تمرير `ConnectionString` مباشرة، لأن الكود موثوق والمتصفح لا. و `OnRunning` يعمل أيضاً مع
الطلبات من الكود، فالصلاحيات تُطبّق في كل مكان.

## 16. التصدير والطباعة و PDF

| الصيغة | من أين |
|---|---|
| **PDF** | زر Print في العارض › Save as PDF (يحافظ على حجم الصفحة)، أو `/myreport/render/{report}?print=1`. |
| **HTML** | العارض › Save as › HTML، أو `/myreport/export/html`، أو `RenderHtmlAsync`. |
| **CSV (Excel)** | العارض › Save as › CSV، أو `/myreport/export/csv`. |
| **JSON** | `/myreport/export/json`: التصميم والبيانات. |

السيرفر لا يصنع ملف PDF بنفسه، بل يعتمد على محرك النصوص في المتصفح عند الطباعة. لهذا يظهر النص العربي
بشكل صحيح.

**الورق المطبوع مسبقاً (شيك، بوليصة شحن)**: الخلفية التي عليها `"print": false` تظهر في العارض فقط ولا تُطبع.

## 17. النشر على السيرفر (Publish / IIS)

```bash
dotnet publish -c Release -o ./publish
```

- تأكد أن مجلد `Reports` موجود في `publish` (إعداد `Content Update` في القسم 5).
- **أكثر من سيرفر أو IIS مع إعادة تشغيل الـ App Pool**: التوكنات تُشفّر بمفاتيح Data Protection. احفظ المفاتيح في مكان
  مشترك وإلا ستظهر رسالة "The report token is invalid" بعد إعادة التشغيل أو على سيرفر آخر:

```csharp
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(@"\\fileserver\keys\myapp"))
    .SetApplicationName("MyApp");
```

- ضع الـ Connection Strings في متغيرات البيئة أو Azure Key Vault أو `appsettings.Production.json` خارج الكود.

## 18. حل المشاكل الشائعة

| المشكلة | السبب والحل |
|---|---|
| `Call services.AddMyReport() before app.MapMyReport()` | أضف `builder.Services.AddMyReport(...)` قبل `builder.Build()`. |
| `The server has no connection named "X"` (400) | أضف `o.AddSqlServer("X", ...)` أو `ConnectionStrings:X` في `appsettings.json`. |
| `There is no report "..."` (404) | تأكد من المسار داخل `Reports`، وأن المجلد يُنسخ عند النشر. |
| `This server does not accept connection strings from the browser` (403) | استخدم `connection="Name"` أو الـ Tag Helper أو توكن. |
| `The report's database connection has no saved password` (500) | التقرير يستخدم اتصال مصمم الويندوز. أضف `"connectionName"` في `dataSource`. |
| `Could not load the report's data: ...` (502) | الاستعلام أو الإجراء فشل، والرسالة من قاعدة البيانات. راجع الصلاحيات وأسماء المعاملات. |
| `The report token is invalid or has expired` (401) | الصفحة أقدم من `TokenLifetime`، أو مفاتيح Data Protection غير مشتركة (القسم 17). أعد تحميل الصفحة. |
| معامل الـ Stored Procedure لا يصله قيمة | اسم معامل التقرير يجب أن يطابق اسم معامل الإجراء (بدون `@`). |
| خطأ CORS في Angular / React | استخدم Proxy في التطوير (القسمان 11 و 12)، و `RequireCors` في الإنتاج (القسم 13). |
| `viewer.js` يرجع 404 | المكتبة بُنيت بدون العارض: شغّل `npm run build:elements` ثم ابنِ `MyReport.AspNetCore` مرة أخرى. |
| التاريخ يظهر يوماً قبل | أرسل التواريخ بصيغة `yyyy-MM-ddTHH:mm:ss` (السيرفر يفعل هذا تلقائياً لتواريخ قاعدة البيانات). |

## 19. بناء الحزم بنفسك

من مجلد المستودع الرئيسي:

```bash
# 1) العارض (مرة واحدة، أو بعد أي تعديل في الواجهة): يُدمج داخل الـ DLL
npm run build:packages

# 2) حزم NuGet → dist/nuget
dotnet pack desktop/MyReport.Core -c Release -o dist/nuget
dotnet pack server/MyReport.AspNetCore -c Release -o dist/nuget

# 3) حزم npm (.tgz) لـ Angular و React
npm run pack:packages
```

لتغيير رقم الإصدار: عدّل `<Version>` في `server/MyReport.AspNetCore/MyReport.AspNetCore.csproj` و
`desktop/MyReport.Core/MyReport.Core.csproj` (بنفس الرقم)، و `version` في `projects/*/package.json`.

### مثال كامل جاهز

في [`server/samples/MyReport.Mvc.Sample`](../server/samples/MyReport.Mvc.Sample) مشروع MVC فيه: Tag Helper، تقرير
JSON، تقرير Stored Procedure بمعامل مقفول، HTML من السيرفر، وتصدير من Controller.

```bash
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -i server/samples/MyReport.Mvc.Sample/setup-database.sql
cd server/samples/MyReport.Mvc.Sample
dotnet run -f net8.0
```
