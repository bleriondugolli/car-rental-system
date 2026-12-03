/* BLY Rent a Car — SQL Server schema (run in SSMS) */
IF DB_ID(N'rent_a_car') IS NULL
BEGIN
    CREATE DATABASE rent_a_car;
END;
GO

USE rent_a_car;
GO

IF OBJECT_ID(N'dbo.rolet', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.rolet (
        ID INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_rolet PRIMARY KEY,
        emri NVARCHAR(50) NOT NULL CONSTRAINT UQ_rolet_emri UNIQUE
    );
END;
GO

IF OBJECT_ID(N'dbo.perdoruesit', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.perdoruesit (
        id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_perdoruesit PRIMARY KEY,
        emri NVARCHAR(50) NOT NULL,
        mbiemri NVARCHAR(50) NOT NULL,
        email NVARCHAR(100) NOT NULL CONSTRAINT UQ_perdoruesit_email UNIQUE,
        telefoni NVARCHAR(20) NOT NULL,
        password_hash NVARCHAR(255) NOT NULL,
        RoletID INT NULL,
        krijuar_me DATETIME2(0) NOT NULL CONSTRAINT DF_perdoruesit_krijuar_me DEFAULT SYSDATETIME()
    );
END;
GO

IF OBJECT_ID(N'dbo.rolet_e_perdoruesve', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.rolet_e_perdoruesve (
        PerdoruesitID INT NOT NULL,
        RoletID INT NOT NULL,
        CONSTRAINT PK_rolet_e_perdoruesve PRIMARY KEY (PerdoruesitID, RoletID),
        CONSTRAINT FK_rep_perdoruesit FOREIGN KEY (PerdoruesitID) REFERENCES dbo.perdoruesit(id),
        CONSTRAINT FK_rep_rolet FOREIGN KEY (RoletID) REFERENCES dbo.rolet(ID)
    );
END;
GO

IF OBJECT_ID(N'dbo.automjetet', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.automjetet (
        id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_automjetet PRIMARY KEY,
        marka NVARCHAR(80) NOT NULL,
        modeli NVARCHAR(100) NOT NULL,
        kategoria NVARCHAR(30) NOT NULL,
        viti SMALLINT NOT NULL,
        cmimi_ditor DECIMAL(10,2) NOT NULL,
        ulset TINYINT NOT NULL,
        transmisioni NVARCHAR(30) NOT NULL,
        karburanti NVARCHAR(30) NOT NULL,
        fotografia NVARCHAR(255) NOT NULL CONSTRAINT DF_automjetet_fotografia DEFAULT N'images/BLY.png',
        krijuar_me DATETIME2(0) NOT NULL CONSTRAINT DF_automjetet_krijuar_me DEFAULT SYSDATETIME(),
        CONSTRAINT CK_automjetet_cmimi CHECK (cmimi_ditor > 0),
        CONSTRAINT CK_automjetet_ulset CHECK (ulset > 0)
    );
END;
GO

IF OBJECT_ID(N'dbo.reservations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.reservations (
        id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_reservations PRIMARY KEY,
        customer_name NVARCHAR(150) NOT NULL,
        email NVARCHAR(190) NOT NULL,
        phone NVARCHAR(40) NOT NULL,
        vehicle NVARCHAR(150) NOT NULL,
        pickup_date DATE NOT NULL,
        return_date DATE NOT NULL,
        created_at DATETIME2(0) NOT NULL CONSTRAINT DF_reservations_created_at DEFAULT SYSDATETIME(),
        CONSTRAINT CK_reservations_dates CHECK (return_date > pickup_date)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.rolet WHERE LOWER(emri) = N'klient')
    INSERT INTO dbo.rolet (emri) VALUES (N'klient');
IF NOT EXISTS (SELECT 1 FROM dbo.rolet WHERE LOWER(emri) = N'admin')
    INSERT INTO dbo.rolet (emri) VALUES (N'admin');
GO

-- Cakto rolin direkt te perdoruesi dhe ruaj rolet ekzistuese gjate migrimit.
IF COL_LENGTH(N'dbo.perdoruesit', N'RoletID') IS NULL
    ALTER TABLE dbo.perdoruesit ADD RoletID INT NULL;
GO

UPDATE p
SET RoletID = COALESCE(existingRole.RoletID,
    (SELECT TOP (1) ID FROM dbo.rolet WHERE LOWER(emri) = N'klient'))
FROM dbo.perdoruesit AS p
OUTER APPLY (
    SELECT TOP (1) ur.RoletID
    FROM dbo.rolet_e_perdoruesve AS ur
    INNER JOIN dbo.rolet AS r ON r.ID = ur.RoletID
    WHERE ur.PerdoruesitID = p.id
    ORDER BY CASE WHEN LOWER(r.emri) = N'admin' THEN 0 ELSE 1 END
) AS existingRole
WHERE p.RoletID IS NULL;
GO

IF EXISTS (SELECT 1 FROM dbo.perdoruesit WHERE RoletID IS NULL)
    THROW 50001, 'Nuk u caktua dot nje rol per te gjithe perdoruesit.', 1;
GO

ALTER TABLE dbo.perdoruesit ALTER COLUMN RoletID INT NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_perdoruesit_rolet')
    ALTER TABLE dbo.perdoruesit ADD CONSTRAINT FK_perdoruesit_rolet
        FOREIGN KEY (RoletID) REFERENCES dbo.rolet(ID);
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.default_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.perdoruesit')
      AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.perdoruesit'), N'RoletID', 'ColumnId')
)
BEGIN
    DECLARE @clientRoleId INT = (SELECT TOP (1) ID FROM dbo.rolet WHERE LOWER(emri) = N'klient');
    DECLARE @defaultSql NVARCHAR(MAX) = N'ALTER TABLE dbo.perdoruesit ADD CONSTRAINT DF_perdoruesit_RoletID DEFAULT ('
        + CONVERT(NVARCHAR(20), @clientRoleId) + N') FOR RoletID';
    EXEC sys.sp_executesql @defaultSql;
END;
GO

-- Makinat qe ishin te shkruara drejtperdrejt ne faqen HTML.
-- Ekzekutimi i perseritur nuk krijon dublikate.
INSERT INTO dbo.automjetet
    (marka, modeli, kategoria, viti, cmimi_ditor, ulset, transmisioni, karburanti, fotografia)
SELECT seed.marka, seed.modeli, seed.kategoria, seed.viti, seed.cmimi_ditor,
       seed.ulset, seed.transmisioni, seed.karburanti, seed.fotografia
FROM (VALUES
    (N'Porsche', N'911', N'Sportive', 2022, 180.00, 2, N'Automatik', N'Benzinë', N'images/911.png'),
    (N'BMW', N'M4', N'Sportive', 2022, 150.00, 4, N'Automatik', N'Benzinë', N'images/bmw.png'),
    (N'Audi', N'R8', N'Sportive', 2022, 220.00, 2, N'Automatik', N'Benzinë', N'images/r8.png'),
    (N'Audi', N'RS6 Avant', N'Sportive', 2022, 190.00, 5, N'Automatik', N'Benzinë', N'images/audi.png'),
    (N'Mercedes', N'AMG', N'Sportive', 2022, 170.00, 5, N'Automatik', N'Benzinë', N'images/mercedes.png'),
    (N'Volkswagen', N'Golf 6', N'Ekonomike', 2022, 25.00, 5, N'Manual', N'Naftë', N'images/golf.png'),
    (N'Toyota', N'Yaris', N'Ekonomike', 2022, 20.00, 5, N'Automatik', N'Hibrid', N'images/yaris.png'),
    (N'Škoda', N'Karoq', N'Ekonomike', 2022, 32.00, 5, N'Manual', N'Naftë', N'images/skoda.png'),
    (N'Volkswagen', N'Golf 7', N'Ekonomike', 2022, 28.00, 5, N'Automatik', N'Naftë', N'images/golf7.png'),
    (N'Volkswagen', N'Touran', N'Familjare', 2022, 60.00, 7, N'Automatik', N'Naftë', N'images/tauran.jpg'),
    (N'Škoda', N'Kodiaq', N'Familjare', 2022, 70.00, 7, N'Automatik', N'Naftë', N'images/kadiaq.png'),
    (N'Toyota', N'RAV4', N'Familjare', 2022, 65.00, 5, N'Automatik', N'Hibrid', N'images/toyota.png'),
    (N'Volkswagen', N'Tiguan', N'Familjare', 2022, 55.00, 5, N'Automatik', N'Naftë', N'images/tiguan.png'),
    (N'Mercedes', N'Benz', N'Familjare', 2022, 75.00, 5, N'Automatik', N'Naftë', N'images/mercedes.png')
) AS seed(marka, modeli, kategoria, viti, cmimi_ditor, ulset, transmisioni, karburanti, fotografia)
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.automjetet AS existing
    WHERE existing.marka = seed.marka AND existing.modeli = seed.modeli
);
GO
