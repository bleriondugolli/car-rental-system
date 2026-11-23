using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

var contentRoot = Directory.GetCurrentDirectory();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
    WebRootPath = Path.Combine(contentRoot, "projekt")
});
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(contentRoot, ".keys")));
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".BLY.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromHours(4);
});

var app = builder.Build();
app.UseSession();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.ToLowerInvariant() ?? "/";
    var publicPage = path is "/" or "/login.html" or "/regjistrohu.html";
    var publicEndpoint = path is "/account/register" or "/account/login";
    var extension = Path.GetExtension(path);
    var publicAsset = path.StartsWith("/images/", StringComparison.Ordinal)
        && extension is ".png" or ".jpg" or ".jpeg" or ".webp" or ".svg"
        || extension is ".css" or ".js" or ".ico";

    if (!publicPage && !publicEndpoint && !publicAsset && context.Session.GetInt32("user_id") is null)
    {
        context.Response.Redirect("/regjistrohu.html");
        return;
    }

    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/", (HttpContext context) => Results.Redirect(
    context.Session.GetInt32("user_id") is null ? "/regjistrohu.html" : "/rentAcar.html"));

var connectionString = builder.Configuration.GetConnectionString("RentACar")
    ?? "Server=localhost,1433;Database=rent_a_car;Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
var passwordHasher = new PasswordHasher<Account>();

if (args.Contains("--create-admin", StringComparer.OrdinalIgnoreCase))
{
    await CreateDefaultAdminAsync(connectionString, passwordHasher);
    return;
}

app.MapPost("/account/register", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var firstName = form["emri"].ToString().Trim();
    var lastName = form["mbiemri"].ToString().Trim();
    var email = form["email"].ToString().Trim().ToLowerInvariant();
    var phone = form["telefoni"].ToString().Trim();
    var password = form["password"].ToString();
    var confirmation = form["confirm_password"].ToString();
    if (firstName.Length is 0 or > 50 || lastName.Length is 0 or > 50
        || email.Length > 100 || !email.Contains('@') || phone.Length is 0 or > 20
        || password.Length < 8 || password.Length > 255 || password != confirmation
        || form["terms"] != "on")
        return Results.Redirect("/regjistrohu.html?error=invalid");

    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using (var existing = new SqlCommand("SELECT TOP (1) id FROM dbo.perdoruesit WHERE email = @email", connection, transaction))
        {
            existing.Parameters.AddWithValue("@email", email);
            if (await existing.ExecuteScalarAsync() is not null)
            {
                await transaction.RollbackAsync();
                return Results.Redirect("/regjistrohu.html?error=used");
            }
        }

        int roleId;
        await using (var role = new SqlCommand("SELECT TOP (1) ID FROM dbo.rolet WHERE emri = N'klient'", connection, transaction))
        {
            roleId = Convert.ToInt32(await role.ExecuteScalarAsync());
        }

        var account = new Account { Name = firstName };
        var hash = passwordHasher.HashPassword(account, password);
        int userId;
        await using (var insert = new SqlCommand(@"
            INSERT INTO dbo.perdoruesit (emri, mbiemri, email, telefoni, password_hash)
            OUTPUT INSERTED.id
            VALUES (@emri, @mbiemri, @email, @telefoni, @password_hash)", connection, transaction))
        {
            insert.Parameters.AddWithValue("@emri", firstName);
            insert.Parameters.AddWithValue("@mbiemri", lastName);
            insert.Parameters.AddWithValue("@email", email);
            insert.Parameters.AddWithValue("@telefoni", phone);
            insert.Parameters.AddWithValue("@password_hash", hash);
            userId = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }

        await using (var assign = new SqlCommand(@"
            INSERT INTO dbo.rolet_e_perdoruesve (PerdoruesitID, RoletID)
            VALUES (@user_id, @role_id)", connection, transaction))
        {
            assign.Parameters.AddWithValue("@user_id", userId);
            assign.Parameters.AddWithValue("@role_id", roleId);
            await assign.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
        context.Session.SetInt32("user_id", userId);
        context.Session.SetString("user_name", firstName);
        return Results.Redirect("/rentAcar.html");
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Registration failed");
        return Results.Problem("Regjistrimi nuk u krye. Kontrollo lidhjen dhe tabelat e databazës.", statusCode: 503);
    }
});

app.MapPost("/account/login", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var email = form["email"].ToString().Trim().ToLowerInvariant();
    var password = form["password"].ToString();
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT TOP (1) id, emri, password_hash FROM dbo.perdoruesit WHERE email = @email", connection);
        command.Parameters.AddWithValue("@email", email);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return Results.Redirect("/login.html?error=invalid");
        var account = new Account { Id = reader.GetInt32(0), Name = reader.GetString(1) };
        var hash = reader.GetString(2);
        reader.Close();
        if (passwordHasher.VerifyHashedPassword(account, hash, password) == PasswordVerificationResult.Failed)
            return Results.Redirect("/login.html?error=invalid");
        context.Session.SetInt32("user_id", account.Id);
        context.Session.SetString("user_name", account.Name);
        return Results.Redirect("/rentAcar.html");
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Login failed");
        return Results.Problem("Hyrja dështoi. Kontrollo lidhjen me databazën.", statusCode: 503);
    }
});

app.MapGet("/api/session", async (HttpContext context) =>
{
    var userId = context.Session.GetInt32("user_id");
    if (userId is null) return Results.Unauthorized();
    return Results.Ok(new
    {
        authenticated = true,
        isAdmin = await IsAdminAsync(connectionString, userId.Value),
        name = context.Session.GetString("user_name") ?? ""
    });
});

app.MapGet("/logout", (HttpContext context) =>
{
    context.Session.Clear();
    return Results.Redirect("/login.html?loggedout=1");
});

app.MapGet("/api/cars", async () =>
{
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(@"
            SELECT id, marka, modeli, kategoria, viti, cmimi_ditor, ulset,
                   transmisioni, karburanti, fotografia
            FROM dbo.automjetet ORDER BY id DESC", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var cars = new List<object>();
        while (await reader.ReadAsync())
            cars.Add(new
            {
                id = reader.GetInt32(0), brand = reader.GetString(1), model = reader.GetString(2),
                category = reader.GetString(3), year = reader.GetInt16(4), dailyPrice = reader.GetDecimal(5),
                seats = reader.GetByte(6), transmission = reader.GetString(7), fuel = reader.GetString(8),
                image = reader.GetString(9)
            });
        return Results.Ok(cars);
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Car list failed");
        return Results.Problem("Lista e veturave nuk mund të ngarkohet.", statusCode: 503);
    }
});

app.MapGet("/admin", async (HttpContext context) =>
{
    var userId = context.Session.GetInt32("user_id");
    if (userId is null) return Results.Redirect("/login.html");
    if (!await IsAdminAsync(connectionString, userId.Value)) return Results.StatusCode(403);
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(@"
            SELECT marka, modeli, kategoria, viti, cmimi_ditor
            FROM dbo.automjetet ORDER BY id DESC", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new StringBuilder();
        while (await reader.ReadAsync())
            rows.Append("<tr><td>").Append(E(reader.GetString(0) + " " + reader.GetString(1)))
                .Append("</td><td>").Append(E(reader.GetString(2))).Append("</td><td>")
                .Append(reader.GetInt16(3)).Append("</td><td>€").Append(reader.GetDecimal(4).ToString("0.00"))
                .Append("</td></tr>");
        var token = context.Session.GetString("csrf") ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        context.Session.SetString("csrf", token);
        var saved = context.Request.Query.ContainsKey("saved") ? "<p class='notice'>Vetura u ruajt me sukses.</p>" : "";
        return Results.Content(AdminPage(context.Session.GetString("user_name") ?? "Admin", token, rows.ToString(), saved), "text/html; charset=utf-8");
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Admin page failed");
        return Results.Problem("Faqja e administratorit nuk mund të lidhet me databazën.", statusCode: 503);
    }
});

app.MapPost("/admin/cars", async (HttpContext context) =>
{
    var userId = context.Session.GetInt32("user_id");
    if (userId is null) return Results.Redirect("/login.html");
    if (!await IsAdminAsync(connectionString, userId.Value)) return Results.StatusCode(403);
    var form = await context.Request.ReadFormAsync();
    var token = context.Session.GetString("csrf");
    if (token is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(form["csrf"].ToString())))
        return Results.BadRequest("Sesioni i formularit ka skaduar. Rifresko faqen.");
    var brand = form["marka"].ToString().Trim();
    var model = form["modeli"].ToString().Trim();
    var category = form["kategoria"].ToString();
    var transmission = form["transmisioni"].ToString();
    var fuel = form["karburanti"].ToString();
    var photo = form["fotografia"].ToString().Trim();
    if (photo.Length == 0) photo = "images/BLY.png";
    var yearOk = int.TryParse(form["viti"], out var year);
    var priceOk = decimal.TryParse(form["cmimi_ditor"], System.Globalization.NumberStyles.Number,
        System.Globalization.CultureInfo.InvariantCulture, out var price);
    var seatsOk = byte.TryParse(form["ulset"], out var seats);
    if (brand.Length is 0 or > 80 || model.Length is 0 or > 100
        || category is not ("Sportive" or "Ekonomike" or "Familjare")
        || !yearOk || year < 1950 || year > DateTime.UtcNow.Year + 1
        || !priceOk || price <= 0 || !seatsOk || seats == 0
        || transmission is not ("Manual" or "Automatik")
        || fuel is not ("Benzinë" or "Naftë" or "Hibrid" or "Elektrik" or "LPG")
        || !System.Text.RegularExpressions.Regex.IsMatch(photo, @"^images/[A-Za-z0-9_.-]+\.(png|jpe?g|webp)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        return Results.BadRequest("Kontrollo fushat e veturës dhe rrugën e fotografisë.");
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(@"
            INSERT INTO dbo.automjetet
                (marka, modeli, kategoria, viti, cmimi_ditor, ulset, transmisioni, karburanti, fotografia)
            VALUES (@brand, @model, @category, @year, @price, @seats, @transmission, @fuel, @photo)", connection);
        command.Parameters.AddWithValue("@brand", brand);
        command.Parameters.AddWithValue("@model", model);
        command.Parameters.AddWithValue("@category", category);
        command.Parameters.AddWithValue("@year", year);
        command.Parameters.AddWithValue("@price", price);
        command.Parameters.AddWithValue("@seats", seats);
        command.Parameters.AddWithValue("@transmission", transmission);
        command.Parameters.AddWithValue("@fuel", fuel);
        command.Parameters.AddWithValue("@photo", photo);
        await command.ExecuteNonQueryAsync();
        var categorySection = category switch
        {
            "Sportive" => "sportive",
            "Ekonomike" => "ekonomike",
            _ => "familjare"
        };
        return Results.Redirect($"/zgjidhMakinen.html#{categorySection}", permanent: false, preserveMethod: false);
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Vehicle save failed");
        return Results.Problem("Vetura nuk u ruajt. Kontrollo tabelën automjetet.", statusCode: 503);
    }
});

app.MapPost("/reservations", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var name = form["name"].ToString().Trim();
    var email = form["email"].ToString().Trim().ToLowerInvariant();
    var phone = form["phone"].ToString().Trim();
    var vehicle = form["vehicle"].ToString().Trim();
    var pickupRaw = form["pickup_date"].ToString();
    var returnRaw = form["return_date"].ToString();
    var legacyVehicles = new HashSet<string>(StringComparer.Ordinal)
    {
        "Porsche 911", "BMW M4", "Audi R8", "Audi RS6 Avant", "Mercedes-AMG", "Volkswagen Golf 6",
        "Toyota Yaris", "Škoda Karoq", "Volkswagen Golf 7", "Volkswagen Touran", "Škoda Kodiaq",
        "Toyota RAV4", "Volkswagen Tiguan", "Mercedes-Benz"
    };
    var pickupOk = DateOnly.TryParseExact(pickupRaw, "yyyy-MM-dd", out var pickup);
    var returnOk = DateOnly.TryParseExact(returnRaw, "yyyy-MM-dd", out var returnDate);
    var validVehicle = legacyVehicles.Contains(vehicle);
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        if (!validVehicle)
        {
            await using var checkCar = new SqlCommand(
                "SELECT TOP (1) 1 FROM dbo.automjetet WHERE CONCAT(marka, N' ', modeli) = @vehicle", connection);
            checkCar.Parameters.AddWithValue("@vehicle", vehicle);
            validVehicle = await checkCar.ExecuteScalarAsync() is not null;
        }
        if (name.Length is 0 or > 150 || email.Length > 190 || !email.Contains('@')
            || phone.Length is 0 or > 40 || !validVehicle || !pickupOk || !returnOk
            || pickup < DateOnly.FromDateTime(DateTime.Today) || returnDate <= pickup)
            return Results.Redirect("/zgjidhMakinen.html?error=invalid#rezervo");
        await using var insert = new SqlCommand(@"
            INSERT INTO dbo.reservations (customer_name, email, phone, vehicle, pickup_date, return_date)
            VALUES (@name, @email, @phone, @vehicle, @pickup, @return)", connection);
        insert.Parameters.AddWithValue("@name", name);
        insert.Parameters.AddWithValue("@email", email);
        insert.Parameters.AddWithValue("@phone", phone);
        insert.Parameters.AddWithValue("@vehicle", vehicle);
        insert.Parameters.AddWithValue("@pickup", pickup.ToDateTime(TimeOnly.MinValue));
        insert.Parameters.AddWithValue("@return", returnDate.ToDateTime(TimeOnly.MinValue));
        await insert.ExecuteNonQueryAsync();
        return Results.Redirect("/zgjidhMakinen.html?reserved=1#rezervo");
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Reservation save failed");
        return Results.Problem("Rezervimi nuk u ruajt. Kontrollo lidhjen dhe tabelën reservations.", statusCode: 503);
    }
});

app.Run();

static async Task<bool> IsAdminAsync(string connectionString, int userId)
{
    await using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new SqlCommand(@"
        SELECT TOP (1) 1
        FROM dbo.rolet_e_perdoruesve AS ur
        INNER JOIN dbo.rolet AS r ON r.ID = ur.RoletID
        WHERE ur.PerdoruesitID = @user_id AND LOWER(r.emri) = N'admin'", connection);
    command.Parameters.AddWithValue("@user_id", userId);
    return await command.ExecuteScalarAsync() is not null;
}

static string E(string value) => HtmlEncoder.Default.Encode(value);

static async Task CreateDefaultAdminAsync(string connectionString, PasswordHasher<Account> passwordHasher)
{
    const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#%*-_";
    var password = Environment.GetEnvironmentVariable("BLY_ADMIN_PASSWORD");
    if (string.IsNullOrEmpty(password))
    {
        password = new string(Enumerable.Range(0, 24)
            .Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
    }
    var email = Environment.GetEnvironmentVariable("BLY_ADMIN_EMAIL") ?? "admin@blyrentacar.com";
    var account = new Account { Name = "Admin" };
    var hash = passwordHasher.HashPassword(account, password);

    await using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();
    await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
    int roleId;
    await using (var role = new SqlCommand("SELECT TOP (1) ID FROM dbo.rolet WHERE LOWER(emri) = N'admin'", connection, transaction))
    {
        roleId = Convert.ToInt32(await role.ExecuteScalarAsync());
    }

    int userId;
    await using (var find = new SqlCommand("SELECT TOP (1) id FROM dbo.perdoruesit WITH (UPDLOCK, HOLDLOCK) WHERE email = @email", connection, transaction))
    {
        find.Parameters.AddWithValue("@email", email);
        var found = await find.ExecuteScalarAsync();
        if (found is null)
        {
            await using var insert = new SqlCommand(@"
                INSERT INTO dbo.perdoruesit (emri, mbiemri, email, telefoni, password_hash)
                OUTPUT INSERTED.id
                VALUES (N'Admin', N'BLY', @email, N'000000000', @hash)", connection, transaction);
            insert.Parameters.AddWithValue("@email", email);
            insert.Parameters.AddWithValue("@hash", hash);
            userId = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            userId = Convert.ToInt32(found);
            await using var update = new SqlCommand(
                "UPDATE dbo.perdoruesit SET password_hash = @hash WHERE id = @id", connection, transaction);
            update.Parameters.AddWithValue("@hash", hash);
            update.Parameters.AddWithValue("@id", userId);
            await update.ExecuteNonQueryAsync();
        }
    }

    await using (var assign = new SqlCommand(@"
        IF NOT EXISTS (
            SELECT 1 FROM dbo.rolet_e_perdoruesve
            WHERE PerdoruesitID = @user_id AND RoletID = @role_id
        )
        INSERT INTO dbo.rolet_e_perdoruesve (PerdoruesitID, RoletID)
        VALUES (@user_id, @role_id)", connection, transaction))
    {
        assign.Parameters.AddWithValue("@user_id", userId);
        assign.Parameters.AddWithValue("@role_id", roleId);
        await assign.ExecuteNonQueryAsync();
    }
    await transaction.CommitAsync();
    Console.WriteLine($"ADMIN_EMAIL={email}");
    Console.WriteLine($"ADMIN_PASSWORD={password}");
}

static string AdminPage(string userName, string csrf, string rows, string notice) => $$"""
<!doctype html><html lang="sq"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Administrimi i veturave — BLY</title>
<style>body{margin:0;padding:36px 18px;background:#081521;color:#f2f8fc;font:16px Arial,sans-serif}main{max-width:900px;margin:auto}h1{color:#38bdf8}.panel{padding:26px;margin:22px 0;background:#10283b;border:1px solid #24435a;border-radius:12px}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(210px,1fr));gap:16px}label{display:block;color:#ccc}input,select{box-sizing:border-box;width:100%;padding:11px;margin-top:7px;background:#091a28;color:#f2f8fc;border:1px solid #35546c;border-radius:5px}button{margin-top:20px;padding:12px 20px;background:#38bdf8;color:#061521;border:0;border-radius:5px;font-weight:bold;cursor:pointer}table{width:100%;border-collapse:collapse}td,th{text-align:left;padding:11px;border-bottom:1px solid #24435a}.notice{padding:12px;color:#a7e8b7;background:#183521;border-radius:5px}a{color:#7dd3fc}</style></head>
<body><main><nav style="display:flex;justify-content:space-between"><a href="/rentAcar.html">Ballina</a><a href="/logout">Dil</a></nav><a href="/rentAcar.html">← Ballina</a><h1>Administrimi i veturave</h1><p>Mirë se erdhe, {{E(userName)}}.</p>{{notice}}
<section class="panel"><h2>Shto veturë</h2><form method="post" action="/admin/cars"><input type="hidden" name="csrf" value="{{csrf}}"><div class="grid">
<label>Marka<input name="marka" maxlength="80" required></label><label>Modeli<input name="modeli" maxlength="100" required></label>
<label>Kategoria<select name="kategoria" required><option value="">Zgjidh</option><option>Sportive</option><option>Ekonomike</option><option>Familjare</option></select></label>
<label>Viti<input name="viti" type="number" min="1950" max="{{DateTime.UtcNow.Year + 1}}" required></label>
<label>Çmimi ditor (€)<input name="cmimi_ditor" type="number" min="0.01" step="0.01" required></label><label>Ulëset<input name="ulset" type="number" min="1" max="255" required></label>
<label>Transmisioni<select name="transmisioni"><option>Manual</option><option>Automatik</option></select></label><label>Karburanti<select name="karburanti"><option>Benzinë</option><option>Naftë</option><option>Hibrid</option><option>Elektrik</option><option>LPG</option></select></label>
<label>Fotografia<input name="fotografia" maxlength="255" placeholder="images/BLY.png"></label></div><button>Ruaje veturën</button></form></section>
<section class="panel"><h2>Veturat e regjistruara</h2><div style="overflow:auto"><table><thead><tr><th>Veturë</th><th>Kategoria</th><th>Viti</th><th>Çmimi/ditë</th></tr></thead><tbody>{{rows}}</tbody></table></div></section>
</main></body></html>
""";

sealed class Account
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
}
