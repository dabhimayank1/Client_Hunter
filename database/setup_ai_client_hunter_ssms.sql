-- ==============================================================================
-- AI CLIENT HUNTER - SQL SERVER DATABASE SETUP SCRIPT (FOR SSMS)
-- ==============================================================================
-- Target: Microsoft SQL Server 2016+ / 2019 / 2022 / SQL Express
-- Tool: SQL Server Management Studio (SSMS) or sqlcmd
-- Instructions:
--   1. Open SSMS (SQL Server Management Studio).
--   2. Connect to your SQL Server instance (e.g. '.' or 'localhost' or '.\SQLEXPRESS').
--   3. Open this file (File -> Open -> File...).
--   4. Click 'Execute' (or press F5).
-- ==============================================================================

USE [master];
GO

SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO

-- 1. Create Database if not exists
IF NOT EXISTS (SELECT [name] FROM sys.databases WHERE [name] = N'ai_client_hunter')
BEGIN
    CREATE DATABASE [ai_client_hunter];
    PRINT 'Database [ai_client_hunter] created successfully.';
END
ELSE
BEGIN
    PRINT 'Database [ai_client_hunter] already exists.';
END
GO

USE [ai_client_hunter];
GO

SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO

-- 2. Create Users Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'Users')
BEGIN
    CREATE TABLE [dbo].[Users] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [Email] NVARCHAR(200) NOT NULL,
        [PasswordHash] NVARCHAR(300) NOT NULL,
        [Role] NVARCHAR(50) NOT NULL DEFAULT (N'admin'),
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_Users] PRIMARY KEY CLUSTERED ([Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_Users_Email] ON [dbo].[Users] ([Email] ASC);
    PRINT 'Table [Users] created.';
END
GO

-- 3. Create Leads Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'Leads')
BEGIN
    CREATE TABLE [dbo].[Leads] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [Name] NVARCHAR(300) NOT NULL,
        [Category] NVARCHAR(100) NULL,
        [City] NVARCHAR(100) NULL,
        [State] NVARCHAR(100) NULL,
        [Country] NVARCHAR(60) NOT NULL DEFAULT (N'India'),
        [WebsiteUrl] NVARCHAR(500) NULL,
        [WebsiteStatus] NVARCHAR(20) NOT NULL DEFAULT (N'unknown'),
        [WebsiteCheckedAt] DATETIME2(7) NULL,
        [Email] NVARCHAR(200) NULL,
        [Phone] NVARCHAR(30) NULL,
        [LeadType] NVARCHAR(20) NOT NULL DEFAULT (N'potential'),
        [Score] INT NOT NULL DEFAULT (0),
        [Status] NVARCHAR(30) NOT NULL DEFAULT (N'new'),
        [DedupeKey] NVARCHAR(300) NULL,
        [FollowUpDueAt] DATETIME2(7) NULL,
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        [UpdatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_Leads] PRIMARY KEY CLUSTERED ([Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_Leads_DedupeKey] ON [dbo].[Leads] ([DedupeKey] ASC) WHERE [DedupeKey] IS NOT NULL;
    CREATE NONCLUSTERED INDEX [IX_Leads_LeadType_Status] ON [dbo].[Leads] ([LeadType] ASC, [Status] ASC);
    PRINT 'Table [Leads] created.';
END
GO

-- 4. Create SourceRecords Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'SourceRecords')
BEGIN
    CREATE TABLE [dbo].[SourceRecords] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [SourceName] NVARCHAR(50) NOT NULL,
        [SourceId] NVARCHAR(100) NOT NULL,
        [SourceUrl] NVARCHAR(500) NOT NULL,
        [RetrievedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        [RawJson] NVARCHAR(MAX) NOT NULL,
        CONSTRAINT [PK_SourceRecords] PRIMARY KEY CLUSTERED ([Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_SourceRecords_SourceName_SourceId] ON [dbo].[SourceRecords] ([SourceName] ASC, [SourceId] ASC);
    PRINT 'Table [SourceRecords] created.';
END
GO

-- 5. Create EvidenceLinks Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'EvidenceLinks')
BEGIN
    CREATE TABLE [dbo].[EvidenceLinks] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [LeadId] BIGINT NOT NULL,
        [SourceRecordId] BIGINT NOT NULL,
        [Note] NVARCHAR(1000) NULL,
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_EvidenceLinks] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_EvidenceLinks_Leads_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [dbo].[Leads] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_EvidenceLinks_SourceRecords_SourceRecordId] FOREIGN KEY ([SourceRecordId]) REFERENCES [dbo].[SourceRecords] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_EvidenceLinks_LeadId] ON [dbo].[EvidenceLinks] ([LeadId] ASC);
    CREATE NONCLUSTERED INDEX [IX_EvidenceLinks_SourceRecordId] ON [dbo].[EvidenceLinks] ([SourceRecordId] ASC);
    PRINT 'Table [EvidenceLinks] created.';
END
GO

-- 6. Create SearchJobs Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'SearchJobs')
BEGIN
    CREATE TABLE [dbo].[SearchJobs] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [City] NVARCHAR(100) NOT NULL,
        [Category] NVARCHAR(100) NOT NULL,
        [Source] NVARCHAR(50) NOT NULL DEFAULT (N'google'),
        [LeadType] NVARCHAR(20) NOT NULL DEFAULT (N'potential'),
        [ResultLimit] INT NOT NULL DEFAULT (50),
        [Status] NVARCHAR(20) NOT NULL DEFAULT (N'queued'),
        [RecordsFound] INT NOT NULL DEFAULT (0),
        [NewLeads] INT NOT NULL DEFAULT (0),
        [Duplicates] INT NOT NULL DEFAULT (0),
        [Error] NVARCHAR(MAX) NULL,
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        [StartedAt] DATETIME2(7) NULL,
        [FinishedAt] DATETIME2(7) NULL,
        CONSTRAINT [PK_SearchJobs] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
    PRINT 'Table [SearchJobs] created.';
END
GO

-- 7. Create CrmActivities Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'CrmActivities')
BEGIN
    CREATE TABLE [dbo].[CrmActivities] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [LeadId] BIGINT NOT NULL,
        [Type] NVARCHAR(50) NOT NULL DEFAULT (N'note'),
        [Channel] NVARCHAR(50) NOT NULL DEFAULT (N'whatsapp'),
        [Note] NVARCHAR(MAX) NOT NULL,
        [OccurredAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        [FollowUpDueAt] DATETIME2(7) NULL,
        CONSTRAINT [PK_CrmActivities] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_CrmActivities_Leads_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [dbo].[Leads] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_CrmActivities_LeadId] ON [dbo].[CrmActivities] ([LeadId] ASC);
    PRINT 'Table [CrmActivities] created.';
END
GO

-- 8. Create LeadScores Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'LeadScores')
BEGIN
    CREATE TABLE [dbo].[LeadScores] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [LeadId] BIGINT NOT NULL,
        [Points] INT NOT NULL,
        [Priority] NVARCHAR(20) NOT NULL DEFAULT (N'potential'),
        [Reasons] NVARCHAR(MAX) NOT NULL,
        [RuleVersion] NVARCHAR(50) NOT NULL DEFAULT (N'v1'),
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_LeadScores] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_LeadScores_Leads_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [dbo].[Leads] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_LeadScores_LeadId] ON [dbo].[LeadScores] ([LeadId] ASC);
    PRINT 'Table [LeadScores] created.';
END
GO

-- 9. Create MessageDrafts Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'MessageDrafts')
BEGIN
    CREATE TABLE [dbo].[MessageDrafts] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [LeadId] BIGINT NOT NULL,
        [Version] INT NOT NULL DEFAULT (1),
        [Channel] NVARCHAR(50) NOT NULL DEFAULT (N'whatsapp'),
        [Subject] NVARCHAR(300) NULL,
        [Body] NVARCHAR(MAX) NOT NULL,
        [Status] NVARCHAR(30) NOT NULL DEFAULT (N'draft'),
        [ApprovedBy] NVARCHAR(100) NULL,
        [ApprovedAt] DATETIME2(7) NULL,
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_MessageDrafts] PRIMARY KEY CLUSTERED ([Id] ASC),
        CONSTRAINT [FK_MessageDrafts_Leads_LeadId] FOREIGN KEY ([LeadId]) REFERENCES [dbo].[Leads] ([Id]) ON DELETE CASCADE
    );

    CREATE NONCLUSTERED INDEX [IX_MessageDrafts_LeadId] ON [dbo].[MessageDrafts] ([LeadId] ASC);
    PRINT 'Table [MessageDrafts] created.';
END
GO

-- 10. Create DoNotContactList Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'DoNotContactList')
BEGIN
    CREATE TABLE [dbo].[DoNotContactList] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [Value] NVARCHAR(200) NOT NULL,
        [Kind] NVARCHAR(50) NOT NULL DEFAULT (N'phone'),
        [Reason] NVARCHAR(300) NULL,
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_DoNotContactList] PRIMARY KEY CLUSTERED ([Id] ASC)
    );

    CREATE UNIQUE NONCLUSTERED INDEX [IX_DoNotContactList_Value] ON [dbo].[DoNotContactList] ([Value] ASC);
    PRINT 'Table [DoNotContactList] created.';
END
GO

-- 11. Create AuditLogs Table
IF NOT EXISTS (SELECT * FROM sys.tables WHERE [name] = N'AuditLogs')
BEGIN
    CREATE TABLE [dbo].[AuditLogs] (
        [Id] BIGINT IDENTITY(1,1) NOT NULL,
        [Action] NVARCHAR(100) NOT NULL,
        [Detail] NVARCHAR(MAX) NOT NULL,
        [Actor] NVARCHAR(100) NOT NULL DEFAULT (N'system'),
        [CreatedAt] DATETIME2(7) NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY CLUSTERED ([Id] ASC)
    );
    PRINT 'Table [AuditLogs] created.';
END
GO

-- 12. Seed Default Admin User if empty
IF NOT EXISTS (SELECT 1 FROM [dbo].[Users])
BEGIN
    -- Password: Admin@12345 (BCrypt Hash)
    INSERT INTO [dbo].[Users] ([Email], [PasswordHash], [Role], [CreatedAt])
    VALUES (N'admin@clienthunter.local', N'$2a$11$N9qo8uLOickgx2ZMRZoMyeIjZAgcfl7p92ldGxad68LJZdL17lhWy', N'admin', SYSUTCDATETIME());
    PRINT 'Default admin user seeded: admin@clienthunter.local / Admin@12345';
END
GO

-- 13. Seed Initial Sample Leads if empty
IF NOT EXISTS (SELECT 1 FROM [dbo].[Leads])
BEGIN
    INSERT INTO [dbo].[Leads] ([Name], [Category], [City], [State], [Country], [WebsiteUrl], [WebsiteStatus], [Phone], [LeadType], [Score], [Status], [DedupeKey], [CreatedAt], [UpdatedAt])
    VALUES 
    (N'Smile Care Dental Clinic', N'Dental Clinic', N'Ahmedabad', N'Gujarat', N'India', NULL, N'not_found', N'+919876543210', N'potential', 85, N'new', N'smilecaredentalclinic|ahmedabad', SYSUTCDATETIME(), SYSUTCDATETIME()),
    (N'Apex Multi-Speciality Clinic', N'Clinic', N'Surat', N'Gujarat', N'India', NULL, N'not_found', N'+919825012345', N'potential', 75, N'new', N'apexmultispecialityclinic|surat', SYSUTCDATETIME(), SYSUTCDATETIME()),
    (N'Royal Dine Restaurant & Banquet', N'Restaurant', N'Ahmedabad', N'Gujarat', N'India', NULL, N'not_found', N'+917926543210', N'potential', 80, N'new', N'royaldinerestaurant|ahmedabad', SYSUTCDATETIME(), SYSUTCDATETIME());
    PRINT 'Sample leads seeded.';
END
GO

-- 14. Verification Output
PRINT '==================================================';
PRINT '   AI CLIENT HUNTER - SSMS SETUP COMPLETED';
PRINT '==================================================';
SELECT 'Users' AS [Table], COUNT(*) AS [TotalRows] FROM [dbo].[Users]
UNION ALL
SELECT 'Leads', COUNT(*) FROM [dbo].[Leads]
UNION ALL
SELECT 'SearchJobs', COUNT(*) FROM [dbo].[SearchJobs]
UNION ALL
SELECT 'SourceRecords', COUNT(*) FROM [dbo].[SourceRecords]
UNION ALL
SELECT 'MessageDrafts', COUNT(*) FROM [dbo].[MessageDrafts];
GO
