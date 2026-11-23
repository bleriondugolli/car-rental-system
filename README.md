# BLY Rent a Car

## Setup automatik i SQL Server ne Windows

Hap PowerShell me **Run as administrator**, shko te dosja `car-rental-system` dhe ekzekuto:

```powershell
.\setup-sqlserver.ps1
```

Skripti aktivizon TCP/IP ne porten 1433, rinis SQL Server-in, ekzekuton `database-sqlserver.sql` dhe verifikon databazen `rent_a_car`. Llogaria Windows qe e nis duhet te kete leje per te krijuar databaza ne SQL Server.

Projekti nuk përdor PHP ose phpMyAdmin. Backend-i është ASP.NET Core (.NET 10), ndërsa databaza është Microsoft SQL Server.

## Nisja

1. Në SSMS, ekzekuto `database-sqlserver.sql` për të krijuar databazën `rent_a_car` dhe tabelat.
2. Sigurohu që shërbimi SQL Server është aktiv. Lidhja standarde përdor Windows Authentication me serverin `localhost`.
3. Nëse ke instance tjetër, cakto connection string para nisjes. Shembull në PowerShell për SQL Express:

   ```powershell
   $env:ConnectionStrings__RentACar = 'Server=localhost\SQLEXPRESS;Database=rent_a_car;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
   ```

   Për SQL Authentication, zëvendëso `Integrated Security=True` me `User ID=...;Password=...`.

4. Në këtë dosje ekzekuto `dotnet run` dhe hape adresën lokale që shfaqet në terminal (zakonisht `http://localhost:5000`).

Faqja publike dhe formularët e hyrjes, regjistrimit e rezervimit lidhen me backend-in .NET. Vizitorët pa hyrë shohin vetëm regjistrimin/hyrjen; regjistrimi krijon llogari `klient`, hap sesionin dhe çon te ballina. Administratori përdor `/admin`. Krijo llogarinë admin një herë me:

```powershell
dotnet run -- --create-admin
```

Komanda krijon `admin@blyrentacar.com` me fjalëkalim të rastësishëm dhe e shfaq në terminal. Ruaje fjalëkalimin; komanda e rivendos nëse ekzekutohet përsëri. Fjalëkalimet ruhen si hash. Pas kalimit nga PHP në .NET, regjistroji përsëri llogaritë e vjetra në këtë databazë.
