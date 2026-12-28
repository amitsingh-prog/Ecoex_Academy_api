/* 5 of 9 - Course page details
   New table: tb_CourseDetails
   Data: adds the page text of courses 1, 2 and 4 where it is missing
   Safe to run again. Run the files in number order.
   Run:  sqlcmd -S "YourServer" -E -C -I -b -d YourDatabase -i 05_course_details.sql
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
/*
  Course page details. Run once on the database, before starting the new API.
  Safe to run again. It adds one table; no existing table or row is changed.

    tb_CourseDetails   the text of a course's detail page, one row per course

  tb_Courses has no place for highlights, audience, tags and so on, so they get their own table.
  The rows below are the text the page showed for courses 1, 2 and 4, so those pages look the same.
  A row that already exists is never overwritten.

  This file has Indian rupee signs and emoji: run it with  sqlcmd -f 65001 -I -b -i 05_course_details.sql
  (or open it in SSMS).
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.tb_CourseDetails') IS NULL
BEGIN
    CREATE TABLE dbo.tb_CourseDetails (
        CourseDetailId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseDetails PRIMARY KEY,
        CourseID       int NOT NULL
            CONSTRAINT FK_CourseDetails_Courses FOREIGN KEY REFERENCES dbo.tb_Courses (CourseID) ON DELETE CASCADE,
        [Level]        nvarchar(50)   NULL,
        [Duration]     nvarchar(50)   NULL,
        [Language]     nvarchar(50)   NULL,
        [Format]       nvarchar(50)   NULL,
        [Certificate]  nvarchar(50)   NULL,
        OverviewTitle  nvarchar(200)  NULL,
        Overview       nvarchar(4000) NULL,   -- one line is a paragraph, several lines are a list
        OfferTitle     nvarchar(200)  NULL,
        OfferText      nvarchar(1000) NULL,
        Highlights     nvarchar(4000) NULL,   -- one per line
        AudienceTitle  nvarchar(200)  NULL,
        Audience       nvarchar(4000) NULL,   -- one per line
        Tags           nvarchar(500)  NULL,   -- separated by commas
        CtaTitle       nvarchar(200)  NULL,
        CtaText        nvarchar(500)  NULL,
        UpdatedAt      datetime2      NOT NULL CONSTRAINT DF_CourseDetails_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_CourseDetails_Course UNIQUE (CourseID)
    );
END;

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 1)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 1)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (1,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        N'For Infrastructure Development Businesses',
        N'A comprehensive understanding of India’s new Solid Waste Management Rules, 2026 and the circular economy opportunities they unlock across collection, processing, material recovery, and waste-to-energy. Participants will explore regulatory compliance, emerging business models, financing mechanisms, technology solutions, and the role of ESG & BRSR in enabling sustainable waste enterprises and access to green finance.',
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'SWM Rules, 2026
Circular Economy Business
Emerging Waste Businesses
EPR, ESG & BRSR
Clean Tech Solutions', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 2)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 2)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (2,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        N'For Infrastructure Development Businesses',
        N'This programme equips stakeholders in infrastructure sector with a practical understanding of Environmental, Social, and Governance (ESG) frameworks and India’s Business Responsibility and Sustainability Reporting (BRSR) requirements mandated by SEBI for rural and urban infrastructure. Participants will explore ESG materiality across the project lifecycle, from planning and design to construction, operations, and decommissioning and develop insights into ESG disclosures, risk management, finance, and alignment with national and international sustainability commitments.',
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'ESG & Infrastructure Lifecycle
BRSR & ESG Reporting
Environmental Management
Green Finance & Due Diligence
ESG as a Strategic Advantage', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

IF EXISTS (SELECT 1 FROM dbo.tb_Courses WHERE CourseID = 4)
   AND NOT EXISTS (SELECT 1 FROM dbo.tb_CourseDetails WHERE CourseID = 4)
    INSERT INTO dbo.tb_CourseDetails (CourseID, [Level], [Duration], [Language], [Format], [Certificate], [OverviewTitle], [Overview], [OfferTitle], [OfferText], [Highlights], [AudienceTitle], [Audience], [Tags], [CtaTitle], [CtaText])
    VALUES (4,
        N'Beginner',
        N'4 Hours',
        N'English',
        N'Live Session',
        N'Yes',
        NULL,
        REPLACE(N'Understand the basics of climate science and sustainability.
Learn ESG principles and the global Net Zero transition.
Explore greenhouse gas emissions and their impact.
Understand international climate frameworks.
Learn about India’s climate commitments.
Explore corporate sustainability and materiality assessment.
Understand the impact of climate and ESG on businesses and industries.', NCHAR(13), N''),
        N'Get ₹900 in Course Credits!',
        N'Register for our course and receive ₹900 in credits, redeemable towards your next course module.',
        REPLACE(N'Introduction to Climate Science
Greenhouse Gases & Their Environmental Impact
Climate Change Impacts & Global Assessments
International Climate Agreements & Frameworks
India''s Climate Commitments & Policy Landscape', NCHAR(13), N''),
        N'Industry & Sustainability Professionals.',
        REPLACE(N'🏗️ Students and graduates aspiring to build careers in sustainability.
🏦 Working professionals exploring ESG and climate-related roles.
📊 ESG, sustainability & risk officers
🏛️ Individuals interested in climate action and the green economy.', NCHAR(13), N''),
        N'ESG, Sustainability, Free Course, Beginner, Environment, CSR',
        N'Ready to lead ESG ?',
        N'Join the next live cohort and earn your Certificate of Participation from EcoEx Academy.');

COMMIT TRANSACTION;
GO
SET NOEXEC OFF;
