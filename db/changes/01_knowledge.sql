/* 1 of 9 - Knowledge pages
   New tables: knowledge_settings, knowledge_master, knowledge_master_details
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 01_knowledge.sql
         (or open it in SSMS, pick the Academy database, and press Execute)
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- Stop here if this is not the Academy database.
IF OBJECT_ID('dbo.tb_Users') IS NULL OR OBJECT_ID('dbo.tb_Courses') IS NULL OR OBJECT_ID('dbo.tb_AdminUsers') IS NULL
BEGIN
    RAISERROR('This is not the Academy database. Nothing was changed.', 16, 1);
    SET NOEXEC ON;
END
GO
/* Knowledge module tables (SQL Server).
   Safe to run again: each table is created only if it does not exist.
   It does not change any existing table. */

IF OBJECT_ID('dbo.knowledge_settings', 'U') IS NULL
CREATE TABLE dbo.knowledge_settings (
    id                 INT            NOT NULL CONSTRAINT PK_knowledge_settings PRIMARY KEY
                                      CONSTRAINT CK_knowledge_settings_one_row CHECK (id = 1),
    logo_url           NVARCHAR(500)  NULL,
    header_title       NVARCHAR(200)  NULL,
    header_description NVARCHAR(1000) NULL,
    header_image_url   NVARCHAR(500)  NULL,
    updated_at         DATETIME2      NULL
);
GO

IF OBJECT_ID('dbo.knowledge_master', 'U') IS NULL
CREATE TABLE dbo.knowledge_master (
    id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_knowledge_master PRIMARY KEY,
    title             NVARCHAR(200) NOT NULL,
    slug              NVARCHAR(220) NOT NULL,
    short_description NVARCHAR(500) NULL,
    image_url         NVARCHAR(500) NULL,
    sort_order        INT           NOT NULL CONSTRAINT DF_knowledge_master_sort DEFAULT 0,
    status            VARCHAR(10)   NOT NULL CONSTRAINT DF_knowledge_master_status DEFAULT 'inactive'
                                    CONSTRAINT CK_knowledge_master_status CHECK (status IN ('active','inactive')),
    is_deleted        BIT           NOT NULL CONSTRAINT DF_knowledge_master_deleted DEFAULT 0,
    created_at        DATETIME2     NOT NULL CONSTRAINT DF_knowledge_master_created DEFAULT SYSDATETIME(),
    updated_at        DATETIME2     NULL,
    created_by        INT           NULL,
    page_json         NVARCHAR(MAX) NULL   -- page header and footer of the detail page
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_knowledge_master_slug'
               AND object_id = OBJECT_ID('dbo.knowledge_master'))
    CREATE UNIQUE INDEX UX_knowledge_master_slug ON dbo.knowledge_master (slug) WHERE is_deleted = 0;
GO

IF OBJECT_ID('dbo.knowledge_master_details', 'U') IS NULL
CREATE TABLE dbo.knowledge_master_details (
    id                  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_knowledge_master_details PRIMARY KEY,
    knowledge_master_id INT           NOT NULL CONSTRAINT FK_knowledge_details_master
                                      REFERENCES dbo.knowledge_master (id),
    section_title       NVARCHAR(200) NOT NULL,
    menu_name           NVARCHAR(60)  NOT NULL,
    card_text           NVARCHAR(200) NULL,
    label               NVARCHAR(200) NULL,
    description         NVARCHAR(MAX) NULL,  -- rich text
    image_url           NVARCHAR(500) NULL,
    blocks_json         NVARCHAR(MAX) NULL,  -- content blocks
    sort_order          INT           NOT NULL CONSTRAINT DF_knowledge_details_sort DEFAULT 0,
    status              VARCHAR(10)   NOT NULL CONSTRAINT DF_knowledge_details_status DEFAULT 'inactive'
                                      CONSTRAINT CK_knowledge_details_status CHECK (status IN ('active','inactive')),
    is_deleted          BIT           NOT NULL CONSTRAINT DF_knowledge_details_deleted DEFAULT 0,
    created_at          DATETIME2     NOT NULL CONSTRAINT DF_knowledge_details_created DEFAULT SYSDATETIME(),
    updated_at          DATETIME2     NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_knowledge_details_master'
               AND object_id = OBJECT_ID('dbo.knowledge_master_details'))
    CREATE INDEX IX_knowledge_details_master ON dbo.knowledge_master_details (knowledge_master_id, sort_order);
GO
SET NOEXEC OFF;
