SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = 'TransitDesk-Schema', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
IF @lockResult < 0 THROW 51000, 'Could not lock TransitDesk schema.', 1;

IF OBJECT_ID('dbo.FoundItems', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.FoundItems (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_FoundItems PRIMARY KEY,
        Category varchar(24) NOT NULL,
        Station varchar(24) NOT NULL,
        FoundOn date NOT NULL,
        Evidence nvarchar(max) NOT NULL,
        Claimed bit NOT NULL CONSTRAINT DF_FoundItems_Claimed DEFAULT 0,
        DemoKey varchar(32) NULL,
        CONSTRAINT CK_FoundItems_Category CHECK (Category IN ('bag','electronics','clothing','keys','other')),
        CONSTRAINT CK_FoundItems_Station CHECK (Station IN ('kadikoy','uskudar','yenikapi','sogutlucesme','bakirkoy'))
    );
    CREATE UNIQUE INDEX IX_FoundItems_DemoKey ON dbo.FoundItems (DemoKey) WHERE DemoKey IS NOT NULL;
    CREATE INDEX IX_FoundItems_Match ON dbo.FoundItems (Category, Station, FoundOn, Id) WHERE Claimed = 0;
    CREATE INDEX IX_FoundItems_Public ON dbo.FoundItems (FoundOn DESC, Id DESC) INCLUDE (Category, Station) WHERE Claimed = 0;

    CREATE TABLE dbo.LostReports (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LostReports PRIMARY KEY,
        TrackingHash binary(32) NOT NULL,
        Category varchar(24) NOT NULL,
        Station varchar(24) NOT NULL,
        LostOn date NOT NULL,
        Email nvarchar(max) NOT NULL,
        Evidence nvarchar(max) NOT NULL,
        State varchar(10) NOT NULL CONSTRAINT DF_LostReports_State DEFAULT 'open',
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_LostReports_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_LostReports_TrackingHash UNIQUE (TrackingHash),
        CONSTRAINT CK_LostReports_State CHECK (State IN ('open','approved','closed')),
        CONSTRAINT CK_LostReports_Category CHECK (Category IN ('bag','electronics','clothing','keys','other')),
        CONSTRAINT CK_LostReports_Station CHECK (Station IN ('kadikoy','uskudar','yenikapi','sogutlucesme','bakirkoy'))
    );
    CREATE INDEX IX_LostReports_Queue ON dbo.LostReports (State, Id DESC);

    CREATE TABLE dbo.StaffAccounts (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StaffAccounts PRIMARY KEY,
        Email nvarchar(254) NOT NULL CONSTRAINT UQ_StaffAccounts_Email UNIQUE,
        PasswordHash nvarchar(500) NOT NULL
    );

    CREATE TABLE dbo.ClaimDecisions (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ClaimDecisions PRIMARY KEY,
        ReportId int NOT NULL CONSTRAINT FK_ClaimDecisions_Report REFERENCES dbo.LostReports(Id),
        FoundItemId int NULL CONSTRAINT FK_ClaimDecisions_FoundItem REFERENCES dbo.FoundItems(Id),
        StaffId int NOT NULL CONSTRAINT FK_ClaimDecisions_Staff REFERENCES dbo.StaffAccounts(Id),
        Decision varchar(10) NOT NULL,
        Note nvarchar(max) NOT NULL,
        RecordedAt datetime2 NOT NULL CONSTRAINT DF_ClaimDecisions_RecordedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_ClaimDecisions_Report UNIQUE (ReportId),
        CONSTRAINT CK_ClaimDecisions_Decision CHECK ((Decision = 'approved' AND FoundItemId IS NOT NULL) OR (Decision = 'closed' AND FoundItemId IS NULL))
    );
    CREATE UNIQUE INDEX IX_ClaimDecisions_OneReturn ON dbo.ClaimDecisions (FoundItemId) WHERE FoundItemId IS NOT NULL;
END;
COMMIT TRANSACTION;
