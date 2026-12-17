-- 作業管理の追加の値。1 行に 1 つの値を持つ縦持ちで、案件・グループ・作業に何個でも付ける値 (リンク)を持つ。
-- OwnerKind は付け先の種類で、1 案件・2 グループ・3 作業。OwnerId は付け先の番号。ProjectId は付け先が属する案件で、案件ごとにまとめて読むために持つ。
-- CategoryNo は値の種類で、1 はリンク。BranchNo は同じ種類の中の何個目かで、並びの順。CodeNo は項目で、リンクは 1 がリンク先、2 が表示名。
-- 値を外すときは IsDeleted = 1 にして、DELETE はしない。付け先の存在は、アプリが検査する。外部キーは付けない。
IF OBJECT_ID(N'dbo.WorkAttribute', N'U') IS NULL
CREATE TABLE dbo.WorkAttribute
(
    Id              int             IDENTITY(1,1) NOT NULL CONSTRAINT PK_WorkAttribute PRIMARY KEY,
    IsDeleted       bit             NOT NULL CONSTRAINT DF_WorkAttribute_IsDeleted DEFAULT (0),
    CreatedAt       datetimeoffset(3) NOT NULL CONSTRAINT DF_WorkAttribute_CreatedAt DEFAULT (SYSDATETIMEOFFSET()),
    CreatedByUserId int             NOT NULL CONSTRAINT CK_WorkAttribute_CreatedByUserId CHECK (CreatedByUserId >= 0),
    UpdatedAt       datetimeoffset(3) NOT NULL CONSTRAINT DF_WorkAttribute_UpdatedAt DEFAULT (SYSDATETIMEOFFSET()),
    UpdatedByUserId int             NOT NULL CONSTRAINT CK_WorkAttribute_UpdatedByUserId CHECK (UpdatedByUserId >= 0),
    ProjectId       int             NOT NULL CONSTRAINT CK_WorkAttribute_ProjectId CHECK (ProjectId >= 1),
    OwnerKind       int             NOT NULL CONSTRAINT CK_WorkAttribute_OwnerKind CHECK (OwnerKind >= 1),
    OwnerId         int             NOT NULL CONSTRAINT CK_WorkAttribute_OwnerId CHECK (OwnerId >= 1),
    CategoryNo      int             NOT NULL CONSTRAINT CK_WorkAttribute_CategoryNo CHECK (CategoryNo >= 1),
    BranchNo        int             NOT NULL CONSTRAINT CK_WorkAttribute_BranchNo CHECK (BranchNo >= 1),
    CodeNo          int             NOT NULL CONSTRAINT CK_WorkAttribute_CodeNo CHECK (CodeNo >= 1),
    Value           nvarchar(2000)  NOT NULL CONSTRAINT DF_WorkAttribute_Value DEFAULT (N'')
);
GO

-- 付け先ごと・種類ごと・枝番ごと・項目ごとに 1 行にする。論理削除された行も含めて一意で、保存のとき、付け先の行を削除済みも含めて探すのにも使う
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_WorkAttribute_OwnerKind_OwnerId_CategoryNo_BranchNo_CodeNo' AND object_id = OBJECT_ID(N'dbo.WorkAttribute'))
CREATE UNIQUE INDEX UX_WorkAttribute_OwnerKind_OwnerId_CategoryNo_BranchNo_CodeNo ON dbo.WorkAttribute (OwnerKind, OwnerId, CategoryNo, BranchNo, CodeNo);
GO

-- 表示する案件の値の読み込み・差分の取得 (論理削除された行も含む)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_WorkAttribute_ProjectId_UpdatedAt' AND object_id = OBJECT_ID(N'dbo.WorkAttribute'))
CREATE INDEX IX_WorkAttribute_ProjectId_UpdatedAt ON dbo.WorkAttribute (ProjectId, UpdatedAt);
GO

-- 今の Link 列の中身を、1 個目のリンクとして写す。すでに行がある付け先は写さないので、何度流しても増えない
INSERT INTO dbo.WorkAttribute (CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, OwnerKind, OwnerId, CategoryNo, BranchNo, CodeNo, Value)
SELECT o.CreatedAt, o.CreatedByUserId, o.UpdatedAt, o.UpdatedByUserId, o.ProjectId, o.OwnerKind, o.OwnerId, 1, 1, 1, o.Link
FROM
(
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, Id AS ProjectId, 1 AS OwnerKind, Id AS OwnerId, Link FROM dbo.WorkProject
    UNION ALL
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, 2, Id, Link FROM dbo.WorkGroup
    UNION ALL
    SELECT CreatedAt, CreatedByUserId, UpdatedAt, UpdatedByUserId, ProjectId, 3, Id, Link FROM dbo.WorkItem
) AS o
WHERE o.Link <> N''
  AND NOT EXISTS (SELECT 1 FROM dbo.WorkAttribute AS a WHERE a.OwnerKind = o.OwnerKind AND a.OwnerId = o.OwnerId AND a.CategoryNo = 1);
GO
