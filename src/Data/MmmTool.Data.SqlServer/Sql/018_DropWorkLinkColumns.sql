-- 案件・グループ・作業の Link 列を落とす。リンクは WorkAttribute に持ち、アプリは Link 列を読み書きしない。
-- Link 列の中身は 017_AddWorkAttribute.sql が WorkAttribute へ写すので、017 のあとに流す。何度流しても同じ形になる。
-- 1.1.0 までのアプリは Link 列を読むので、この DB の作業管理を使えなくなる。
ALTER TABLE dbo.WorkProject DROP CONSTRAINT IF EXISTS DF_WorkProject_Link;
ALTER TABLE dbo.WorkProject DROP COLUMN IF EXISTS Link;
GO

ALTER TABLE dbo.WorkGroup DROP CONSTRAINT IF EXISTS DF_WorkGroup_Link;
ALTER TABLE dbo.WorkGroup DROP COLUMN IF EXISTS Link;
GO

ALTER TABLE dbo.WorkItem DROP CONSTRAINT IF EXISTS DF_WorkItem_Link;
ALTER TABLE dbo.WorkItem DROP COLUMN IF EXISTS Link;
GO
