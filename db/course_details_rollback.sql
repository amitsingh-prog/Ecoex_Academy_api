/*
  Removes the course page details table. Everything typed into the "Page details" form is lost;
  take a backup first. No other table is touched.
*/
IF OBJECT_ID('dbo.tb_CourseDetails') IS NOT NULL
    DROP TABLE dbo.tb_CourseDetails;
