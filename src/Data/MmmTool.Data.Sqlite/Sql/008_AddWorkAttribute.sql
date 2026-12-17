-- 作業管理の追加の値の表を作り、Link 列の中身を写して、Link 列を落とす。
-- 表は schema.sql にも同じ定義を持つ。起動時の点検は版のスクリプトより後に流れるので、写す前に、このスクリプトで表を作る。
CREATE TABLE IF NOT EXISTS WorkAttribute
(
    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
    IsDeleted       INTEGER NOT NULL DEFAULT 0 CHECK (IsDeleted IN (0, 1)),
    CreatedAt       TEXT    NOT NULL,
    CreatedByUserId INTEGER NOT NULL CHECK (CreatedByUserId >= 0),
    UpdatedAt       TEXT    NOT NULL,
    UpdatedByUserId INTEGER NOT NULL CHECK (UpdatedByUserId >= 0),
    ProjectId       INTEGER NOT NULL CHECK (ProjectId >= 1),
    OwnerKind       INTEGER NOT NULL CHECK (OwnerKind >= 1),
    OwnerId         INTEGER NOT NULL CHECK (OwnerId >= 1),
    CategoryNo      INTEGER NOT NULL CHECK (CategoryNo >= 1),
    BranchNo        INTEGER NOT NULL CHECK (BranchNo >= 1),
    CodeNo          INTEGER NOT NULL CHECK (CodeNo >= 1),
    Value           TEXT    NOT NULL DEFAULT '' CHECK (length(Value) <= 2000)
);

-- 日時は、形をそろえるため、付け先の行の文字をそのまま写す。すでに行がある付け先は写さない
INSERT INTO WorkAttribute (IsDeleted, CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, OwnerKind, OwnerId, CategoryNo, BranchNo, CodeNo, Value)
SELECT 0, o.CreatedAt, o.CreatedByUserId, o.UpdatedAt, o.UpdatedByUserId, o.ProjectId, o.OwnerKind, o.OwnerId, 1, 1, 1, o.Link
FROM
(
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, Id AS ProjectId, 1 AS OwnerKind, Id AS OwnerId, Link FROM WorkProject
    UNION ALL
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, 2, Id, Link FROM WorkGroup
    UNION ALL
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, 3, Id, Link FROM WorkItem
) AS o
WHERE o.Link <> ''
  AND NOT EXISTS (SELECT 1 FROM WorkAttribute AS a WHERE a.OwnerKind = o.OwnerKind AND a.OwnerId = o.OwnerId AND a.CategoryNo = 1);

ALTER TABLE WorkProject DROP COLUMN Link;
ALTER TABLE WorkGroup DROP COLUMN Link;
ALTER TABLE WorkItem DROP COLUMN Link;
