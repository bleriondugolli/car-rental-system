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
