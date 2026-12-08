-- Run once in SSMS, before the new build goes live.
-- Adds only what the existing dwaarix_* tables do not have:
--   1. dwaarix_EmergencyAlerts
--   2. Notification types for emergencies and visitor entry, exit and cancel
USE atmparking;
GO

IF OBJECT_ID('dbo.dwaarix_EmergencyAlerts') IS NULL
BEGIN
    CREATE TABLE dbo.dwaarix_EmergencyAlerts
    (
        EmergencyAlertId  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_dwaarix_EmergencyAlerts PRIMARY KEY,
        SocietyId         int            NOT NULL,
        AlertType         nvarchar(30)   NOT NULL,
        Message           nvarchar(250)  NOT NULL,
        RaisedByUserId    bigint         NOT NULL,
        RaisedAtUtc       datetime2      NOT NULL CONSTRAINT DF_dwaarix_EmergencyAlerts_RaisedAt DEFAULT SYSUTCDATETIME(),
        IsResolved        bit            NOT NULL CONSTRAINT DF_dwaarix_EmergencyAlerts_IsResolved DEFAULT 0,
        ResolvedAtUtc     datetime2      NULL,
        ResolvedByUserId  bigint         NULL,
        CONSTRAINT FK_dwaarix_EmergencyAlerts_Society  FOREIGN KEY (SocietyId)        REFERENCES dbo.dwaarix_SocietyMaster (SocietyId),
        CONSTRAINT FK_dwaarix_EmergencyAlerts_RaisedBy FOREIGN KEY (RaisedByUserId)   REFERENCES dbo.dwaarix_UsersMaster (UserId),
        CONSTRAINT FK_dwaarix_EmergencyAlerts_Resolver FOREIGN KEY (ResolvedByUserId) REFERENCES dbo.dwaarix_UsersMaster (UserId)
    );
    CREATE INDEX IX_dwaarix_EmergencyAlerts_Society ON dbo.dwaarix_EmergencyAlerts (SocietyId, IsResolved, RaisedAtUtc DESC);
END
GO

DECLARE @new TABLE (TypeCode nvarchar(40), TypeName nvarchar(100));
INSERT @new VALUES
    ('EMERGENCY',         'Emergency alert'),
    ('VISITOR_ENTERED',   'Visitor entered'),
    ('VISITOR_EXITED',    'Visitor exited'),
    ('VISITOR_CANCELLED', 'Visitor cancelled');

IF OBJECTPROPERTY(OBJECT_ID('dbo.dwaarix_NotificationTypes'), 'TableHasIdentity') = 1
    INSERT dbo.dwaarix_NotificationTypes (TypeCode, TypeName, IsActive)
    SELECT n.TypeCode, n.TypeName, 1 FROM @new n
    WHERE NOT EXISTS (SELECT 1 FROM dbo.dwaarix_NotificationTypes t WHERE t.TypeCode = n.TypeCode);
ELSE
    INSERT dbo.dwaarix_NotificationTypes (NotificationTypeId, TypeCode, TypeName, IsActive)
    SELECT (SELECT MAX(NotificationTypeId) FROM dbo.dwaarix_NotificationTypes) + ROW_NUMBER() OVER (ORDER BY n.TypeCode),
           n.TypeCode, n.TypeName, 1
    FROM @new n
    WHERE NOT EXISTS (SELECT 1 FROM dbo.dwaarix_NotificationTypes t WHERE t.TypeCode = n.TypeCode);
GO

SELECT * FROM dbo.dwaarix_NotificationTypes ORDER BY NotificationTypeId;
GO
