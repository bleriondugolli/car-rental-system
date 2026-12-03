using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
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
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = ".BLY.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
    });
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".BLY.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromHours(4);
});

var app = builder.Build();
app.UseSession();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true
        && int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
    {
        context.Session.SetInt32("user_id", userId);
        context.Session.SetString("user_name", context.User.Identity.Name ?? "Përdorues");
    }
    await next();
});
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value?.ToLowerInvariant() ?? "/";
    var publicPage = path is "/" or "/login.html" or "/regjistrohu.html";
    var publicEndpoint = path is "/account/register" or "/account/login" or "/contact/send";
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
var connectionString = builder.Configuration.GetConnectionString("RentACar")
    ?? "Server=localhost,1433;Database=rent_a_car;Integrated Security=True;Encrypt=True;TrustServerCertificate=True";
app.MapGet("/", async (HttpContext context) =>
{
    var userId = context.Session.GetInt32("user_id");
    if (userId is null) return Results.Redirect("/regjistrohu.html");
    return Results.Redirect(await IsAdminAsync(connectionString, userId.Value) ? "/admin" : "/rentAcar.html");
});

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
            INSERT INTO dbo.perdoruesit (emri, mbiemri, email, telefoni, password_hash, RoletID)
            OUTPUT INSERTED.id
            VALUES (@emri, @mbiemri, @email, @telefoni, @password_hash, @role_id)", connection, transaction))
        {
            insert.Parameters.AddWithValue("@emri", firstName);
            insert.Parameters.AddWithValue("@mbiemri", lastName);
            insert.Parameters.AddWithValue("@email", email);
            insert.Parameters.AddWithValue("@telefoni", phone);
            insert.Parameters.AddWithValue("@password_hash", hash);
            insert.Parameters.AddWithValue("@role_id", roleId);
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
        await SignInAsync(context, userId, firstName);
        return Results.Redirect(await IsAdminAsync(connectionString, userId) ? "/admin" : "/rentAcar.html");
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
        await SignInAsync(context, account.Id, account.Name);
        return Results.Redirect("/rentAcar.html");
    }
    catch (SqlException exception)
    {
        app.Logger.LogError(exception, "Login failed");
        return Results.Problem("Hyrja dështoi. Kontrollo lidhjen me databazën.", statusCode: 503);
    }
});

app.MapPost("/contact/send", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var name = form["Emri"].ToString().Trim();
    var email = form["Email"].ToString().Trim();
    var phone = form["Telefoni"].ToString().Trim();
    var messageText = form["Mesazhi"].ToString().Trim();

    if (name.Length is 0 or > 150 || email.Length is 0 or > 190
        || phone.Length > 40 || messageText.Length is 0 or > 5000
        || !System.Net.Mail.MailAddress.TryCreate(email, out var replyAddress)
        || !string.Equals(replyAddress.Address, email, StringComparison.OrdinalIgnoreCase))
        return Results.Json(new { message = "Kontrollo emrin, email-in dhe mesazhin." }, statusCode: 400);

    var smtpHost = builder.Configuration["Email:SmtpHost"] ?? "smtp.gmail.com";
    var smtpPort = int.TryParse(builder.Configuration["Email:SmtpPort"], out var configuredPort) ? configuredPort : 587;
    var smtpUser = builder.Configuration["Email:SmtpUser"] ?? "blerjondugolli05@gmail.com";
    var smtpPassword = builder.Configuration["Email:SmtpPassword"]?.Replace(" ", "", StringComparison.Ordinal);
    if (string.IsNullOrWhiteSpace(smtpPassword))
        return Results.Json(new { message = "Email-i nuk mund të dërgohet pa konfiguruar fjalëkalimin e aplikacionit SMTP në server." }, statusCode: 503);

    try
    {
        using var mail = new System.Net.Mail.MailMessage
        {
            From = new System.Net.Mail.MailAddress(smtpUser, "BLY Rent a Car"),
            Subject = $"Mesazh nga faqja e kontaktit - {name}",
            Body = $"Emri: {name}\nEmail: {email}\nTelefoni: {(phone.Length == 0 ? "Nuk është dhënë" : phone)}\n\nMesazhi:\n{messageText}",
            IsBodyHtml = false
        };
        mail.To.Add("blerjondugolli05@gmail.com");
        mail.ReplyToList.Add(replyAddress);

        using var smtp = new System.Net.Mail.SmtpClient(smtpHost, smtpPort)
        {
            EnableSsl = true,
            Credentials = new System.Net.NetworkCredential(smtpUser, smtpPassword)
        };
        await smtp.SendMailAsync(mail);
        return Results.Ok(new { message = "Mesazhi u dërgua me sukses. Mund të shkruash një mesazh të ri." });
    }
    catch (System.Net.Mail.SmtpException exception)
    {
        app.Logger.LogError(exception, "Contact email delivery failed");
        var networkError = exception.InnerException is System.Net.Sockets.SocketException or System.Net.WebException;
        var message = networkError
            ? "Serveri nuk u lidh me Gmail SMTP. Kontrollo internetin ose firewall-in për portin 587."
            : "Gmail e refuzoi dërgimin. Kontrollo App Password-in dhe që verifikimi me dy hapa është aktiv.";
        return Results.Json(new { message }, statusCode: 502);
    }
    catch (Exception exception)
    {
        app.Logger.LogError(exception, "Contact email delivery failed");
        return Results.Json(new { message = "Ndodhi një gabim gjatë dërgimit. Të dhënat mbetën në formular; provo përsëri." }, statusCode: 502);
    }
});

app.MapGet("/api/contact/status", () =>
{
    var passwordConfigured = !string.IsNullOrWhiteSpace(builder.Configuration["Email:SmtpPassword"]);
    return Results.Ok(new { smtpConfigured = passwordConfigured, smtpHost = builder.Configuration["Email:SmtpHost"] ?? "smtp.gmail.com", smtpPort = builder.Configuration["Email:SmtpPort"] ?? "587" });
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

app.MapGet("/logout", async (HttpContext context) =>
{
    context.Session.Clear();
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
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
        var rows = new StringBuilder();
        var carCount = 0;
        using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                carCount++;
                rows.Append("<tr><td><strong>").Append(E(reader.GetString(0) + " " + reader.GetString(1)))
                    .Append("</strong></td><td><span class='category-tag'>").Append(E(reader.GetString(2)))
                    .Append("</span></td><td>").Append(reader.GetInt16(3)).Append("</td><td class='price'>")
                    .Append('\u20AC').Append(reader.GetDecimal(4).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(" <small>/ dit&#235;</small></td></tr>");
            }
        }

        int reservationCount;
        int customerCount;
        int budgetCarCount;
        await using (var stats = new SqlCommand(@"
            SELECT
                (SELECT COUNT(*) FROM dbo.reservations),
                (SELECT COUNT(*) FROM dbo.perdoruesit p INNER JOIN dbo.rolet r ON r.ID = p.RoletID WHERE LOWER(r.emri) = N'klient'),
                (SELECT COUNT(*) FROM dbo.automjetet WHERE cmimi_ditor <= 30)", connection))
        {
            await using var statsReader = await stats.ExecuteReaderAsync();
            await statsReader.ReadAsync();
            reservationCount = statsReader.GetInt32(0);
            customerCount = statsReader.GetInt32(1);
            budgetCarCount = statsReader.GetInt32(2);
        }

        var reservationRows = new StringBuilder();
        await using (var reservations = new SqlCommand(@"
            SELECT TOP (6) customer_name, vehicle, pickup_date, return_date, email
            FROM dbo.reservations ORDER BY created_at DESC, id DESC", connection))
        {
            await using var reservationReader = await reservations.ExecuteReaderAsync();
            while (await reservationReader.ReadAsync())
            {
                reservationRows.Append("<tr><td><strong>").Append(E(reservationReader.GetString(0)))
                    .Append("</strong><small class='subline'>").Append(E(reservationReader.GetString(4)))
                    .Append("</small></td><td>").Append(E(reservationReader.GetString(1)))
                    .Append("</td><td>").Append(reservationReader.GetDateTime(2).ToString("dd.MM.yyyy"))
                    .Append(" &ndash; ").Append(reservationReader.GetDateTime(3).ToString("dd.MM.yyyy"))
                    .Append("</td></tr>");
            }
        }
        if (reservationRows.Length == 0)
            reservationRows.Append("<tr><td colspan='3' class='empty-state'>Ende nuk ka rezervime t&euml; regjistruara.</td></tr>");
        var token = context.Session.GetString("csrf") ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        context.Session.SetString("csrf", token);
        var saved = context.Request.Query.ContainsKey("saved") ? "<p class='notice'>Vetura u ruajt me sukses.</p>" : "";
        return Results.Content(AdminPage(context.Session.GetString("user_name") ?? "Admin", token,
            carCount, reservationCount, customerCount, budgetCarCount, rows.ToString(), reservationRows.ToString(), saved),
            "text/html; charset=utf-8");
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
        return Results.Redirect("/admin?saved=1#cars", permanent: false, preserveMethod: false);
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
    var pickupOk = DateOnly.TryParseExact(pickupRaw, "yyyy-MM-dd", out var pickup);
    var returnOk = DateOnly.TryParseExact(returnRaw, "yyyy-MM-dd", out var returnDate);
    var validVehicle = false;
    try
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using (var checkCar = new SqlCommand(
            "SELECT TOP (1) 1 FROM dbo.automjetet WHERE CONCAT(marka, N' ', modeli) = @vehicle", connection))
        {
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

static Task SignInAsync(HttpContext context, int userId, string userName)
{
    var identity = new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, userId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new Claim(ClaimTypes.Name, userName)
    ],
    CookieAuthenticationDefaults.AuthenticationScheme);
    var principal = new ClaimsPrincipal(identity);
    var properties = new AuthenticationProperties
    {
        IsPersistent = true,
        AllowRefresh = true,
        ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30)
    };
    return context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
}

static async Task<bool> IsAdminAsync(string connectionString, int userId)
{
    await using var connection = new SqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new SqlCommand(@"
        SELECT TOP (1) 1
        FROM dbo.perdoruesit AS p
        INNER JOIN dbo.rolet AS r ON r.ID = p.RoletID
        WHERE p.id = @user_id AND LOWER(r.emri) = N'admin'", connection);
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
                INSERT INTO dbo.perdoruesit (emri, mbiemri, email, telefoni, password_hash, RoletID)
                OUTPUT INSERTED.id
                VALUES (N'Admin', N'BLY', @email, N'000000000', @hash, @role_id)", connection, transaction);
            insert.Parameters.AddWithValue("@email", email);
            insert.Parameters.AddWithValue("@hash", hash);
            insert.Parameters.AddWithValue("@role_id", roleId);
            userId = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            userId = Convert.ToInt32(found);
            await using var update = new SqlCommand(
                "UPDATE dbo.perdoruesit SET password_hash = @hash, RoletID = @role_id WHERE id = @id", connection, transaction);
            update.Parameters.AddWithValue("@hash", hash);
            update.Parameters.AddWithValue("@role_id", roleId);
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

static string AdminPage(string userName, string csrf, int carCount, int reservationCount,
    int customerCount, int budgetCarCount, string rows, string reservationRows, string notice) => $$"""
<!doctype html>
<html lang="sq">
<head>
  <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Administrimi | BLY Rent a Car</title><link rel="stylesheet" href="/admin.css">
</head>
<body class="admin-body">
  <aside class="sidebar">
    <a class="brand" href="/"><span class="brand-mark">B</span><span>BLY <small>RENT A CAR</small></span></a>
    <p class="side-label">MENUJA KRYESORE</p>
    <nav class="side-nav" aria-label="Navigimi i administratorit">
      <a class="side-link" href="/rentAcar.html"><span class="nav-icon">&#8962;</span>Ballina</a>
        <a class="side-link active" href="#overview"><span class="nav-icon">&#9638;</span>P&euml;rmbledhja</a>
      <a class="side-link" href="#reservations"><span class="nav-icon">&#9633;</span>Rezervimet</a>
      <a class="side-link" href="#cars"><span class="nav-icon">&#9645;</span>Automjetet</a>
      <a class="side-link" href="#add-car"><span class="nav-icon">&#10010;</span>Shto vetur&euml;</a>
    </nav>
    <div class="sidebar-footer"><span class="live-dot"></span>Sistemi &euml;sht&euml; aktiv<small>BLY Rent a Car</small></div>
  </aside>

  <div class="main-shell">
    <header class="topbar">
      <a class="topbar-brand" href="/">BLY Rent a Car</a>
      <label class="topbar-search"><span aria-hidden="true">&#128269;</span><input id="admin-search" type="search" placeholder="Kerko klient, automjet ose rezervim..." aria-label="Kerko klient, automjet ose rezervim"></label>
      <div class="topbar-right"><span class="db-status"><span class="live-dot"></span>SQL Server &middot; Lidhur</span>
        <div class="user-chip"><span class="avatar">{{E(userName.Length > 0 ? userName[..1].ToUpperInvariant() : "A")}}</span>
          <span><strong>{{E(userName)}}</strong><small>Administrator</small></span></div>
        <a class="logout" href="/logout">Dil</a>
      </div>
    </header>

    <main class="content" id="overview">
      <div class="page-heading"><div><p class="eyebrow">MENAXHIMI I FLOT&Euml;S</p>
        <h1>P&euml;rmbledhja</h1><p class="intro">Kontrollo automjetet, rezervimet dhe klient&euml;t nga nj&euml; vend i vet&euml;m.</p></div>
        <a class="primary-button" href="#add-car">&#43; Shto vetur&euml;</a></div>
      {{notice}}

      <section class="stat-grid" aria-label="Statistikat e sistemit">
        <article class="stat-card"><span class="stat-icon blue">&#9645;</span><p>Automjete gjithsej</p><strong>{{carCount}}</strong><small>N&euml; flot&euml;n e regjistruar</small></article>
        <article class="stat-card"><span class="stat-icon violet">&#9633;</span><p>Rezervime</p><strong>{{reservationCount}}</strong><small>T&euml; ruajtura n&euml; sistem</small></article>
        <article class="stat-card"><span class="stat-icon green">&#9786;</span><p>Klient&euml;</p><strong>{{customerCount}}</strong><small>Llogari aktive</small></article>
        <article class="stat-card"><span class="stat-icon amber">&#8364;</span><p>Tarif&euml; ekonomike</p><strong>{{budgetCarCount}}</strong><small>Automjete deri n&euml; 30 &#8364; / dit&#235;</small></article>
      </section>

      <section class="panel" id="reservations">
        <div class="panel-heading"><div><h2>Rezervimet e fundit</h2><p>Rezervimet m&euml; t&euml; reja t&euml; regjistruara nga klient&euml;t.</p></div>
          <span class="panel-count">{{reservationCount}} gjithsej</span></div>
        <div class="table-wrap"><table><thead><tr><th>KLIENTI</th><th>AUTOMJETI</th><th>PERIUDHA E QIRAS&Euml;</th></tr></thead>
          <tbody>{{reservationRows}}</tbody></table></div>
      </section>

      <section class="panel" id="cars">
        <div class="panel-heading"><div><h2>Flota e automjeteve</h2><p>Automjetet dhe tarifat ditore n&euml; databaz&euml;.</p></div>
          <a class="secondary-button" href="#add-car">Menaxho floten</a></div>
        <div class="table-wrap"><table><thead><tr><th>AUTOMJETI</th><th>KATEGORIA</th><th>VITI</th><th>&Ccedil;MIMI DITOR</th></tr></thead>
          <tbody>{{rows}}</tbody></table></div>
      </section>

      <section class="panel form-panel" id="add-car">
        <div class="panel-heading"><div><h2>Regjistro automjet</h2><p>Shto nj&euml; vetur&euml; t&euml; re n&euml; flot&euml;.</p></div></div>
        <form method="post" action="/admin/cars" class="car-form">
          <input type="hidden" name="csrf" value="{{csrf}}">
          <label>Marka<input name="marka" maxlength="80" placeholder="p.sh. Toyota" required></label>
          <label>Modeli<input name="modeli" maxlength="100" placeholder="p.sh. Corolla" required></label>
          <label>Kategoria<select name="kategoria" required><option value="">Zgjidh kategorin&euml;</option><option>Sportive</option><option>Ekonomike</option><option>Familjare</option></select></label>
          <label>Viti<input name="viti" type="number" min="1950" max="{{DateTime.UtcNow.Year + 1}}" placeholder="2024" required></label>
          <label>&Ccedil;mimi ditor (EUR)<input name="cmimi_ditor" type="number" min="0.01" step="0.01" placeholder="35.00" required></label>
          <label>Ul&euml;set<input name="ulset" type="number" min="1" max="255" placeholder="5" required></label>
          <label>Transmisioni<select name="transmisioni"><option>Manual</option><option>Automatik</option></select></label>
          <label>Karburanti<select name="karburanti"><option>Benzin&#235;</option><option>Naft&#235;</option><option>Hibrid</option><option>Elektrik</option><option>LPG</option></select></label>
          <label class="wide-field">Fotografia<input name="fotografia" maxlength="255" placeholder="images/BLY.png"></label>
          <div class="form-actions"><button class="primary-button" type="submit">Ruaj automjetin</button></div>
        </form>
      </section>
      <footer class="page-footer">BLY Rent a Car <span>&middot;</span> Paneli i administrimit</footer>
    </main>
  </div>
  <script src="/admin.js" defer></script>
</body>
</html>
""";

sealed class Account
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
}
