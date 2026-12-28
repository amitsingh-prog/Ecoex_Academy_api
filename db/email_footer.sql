/*
  The email footer, unsubscribe list and email blocks.
    tb_EmailFooter       new table: the footer settings (one row)
    tb_EmailUnsubscribes new table: addresses that asked for no more webinar mails
    tb_Webinars          new column BodyBlocks: the images and buttons of a mail, so it can be edited again
  Nothing existing is changed or removed. Run webinar.sql first. Safe to run twice.
  Run it before starting the new API. Undo with email_footer_rollback.sql.

  sqlcmd -S localhost\SQLEXPRESS -E -d <database> -I -b -i email_footer.sql
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_EmailFooter') IS NULL
    CREATE TABLE dbo.tb_EmailFooter
    (
        Id           int            NOT NULL CONSTRAINT PK_tb_EmailFooter PRIMARY KEY
                                    CONSTRAINT CK_tb_EmailFooter_OneRow CHECK (Id = 1),
        ImagePath    nvarchar(300)  NULL,
        ImageWidth   int            NOT NULL CONSTRAINT DF_tb_EmailFooter_Width DEFAULT 160,
        FacebookUrl  nvarchar(500)  NULL,
        InstagramUrl nvarchar(500)  NULL,
        LinkedInUrl  nvarchar(500)  NULL,
        YouTubeUrl   nvarchar(500)  NULL,
        CompanyName  nvarchar(200)  NOT NULL,
        Address      nvarchar(300)  NOT NULL,
        AddressLink  nvarchar(500)  NULL,
        Note         nvarchar(500)  NULL,
        BaseUrl      nvarchar(300)  NULL,
        UpdatedBy    nvarchar(190)  NOT NULL,
        UpdatedAt    datetime2      NOT NULL
    );

IF OBJECT_ID('dbo.tb_EmailUnsubscribes') IS NULL
    CREATE TABLE dbo.tb_EmailUnsubscribes
    (
        Email          nvarchar(256) NOT NULL CONSTRAINT PK_tb_EmailUnsubscribes PRIMARY KEY,
        UnsubscribedAt datetime2     NOT NULL,
        IpAddress      nvarchar(64)  NULL
    );

IF OBJECT_ID('dbo.tb_Webinars') IS NULL
    THROW 50000, 'Run webinar.sql first.', 1;

IF COL_LENGTH('dbo.tb_Webinars', 'BodyBlocks') IS NULL
    ALTER TABLE dbo.tb_Webinars ADD BodyBlocks nvarchar(max) NULL;

COMMIT;
PRINT 'Done: the email footer tables and tb_Webinars.BodyBlocks are ready.';
