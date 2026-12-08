-- Read-only. Run in SSMS and send the results back.
-- The app writes a few text values into columns whose allowed values are not documented.
-- If your data or mobile app uses other words, change DbValues in Models/Entities.cs.
USE atmparking;

SELECT DISTINCT RequestSource FROM dbo.dwaarix_VisitorRequests;
SELECT DISTINCT Decision, RequestSource FROM dbo.dwaarix_VisitorDecisions;
SELECT DISTINCT DeliveryStatus, ApprovalStatus FROM dbo.dwaarix_DeliveryEntries;
SELECT DISTINCT DeliveryChannel FROM dbo.dwaarix_Notifications;
SELECT DISTINCT RelationshipType FROM dbo.dwaarix_FlatResidents;
SELECT SocietyId, SocietyName, TimeZoneId FROM dbo.dwaarix_SocietyMaster;

-- Rules that limit which values are allowed
SELECT OBJECT_NAME(parent_object_id) AS TableName, name, definition
FROM sys.check_constraints WHERE OBJECT_NAME(parent_object_id) LIKE 'dwaarix[_]%';

-- Identity columns, and NOT NULL columns without a default, on the tables the app inserts into
SELECT t.name AS TableName, c.name AS ColumnName, TYPE_NAME(c.user_type_id) AS DataType,
       c.is_identity, c.is_nullable
FROM sys.columns c
JOIN sys.tables t ON t.object_id = c.object_id
WHERE t.name IN ('dwaarix_VisitorRequests','dwaarix_VisitorDecisions','dwaarix_VisitorGateEntries',
                 'dwaarix_DeliveryEntries','dwaarix_Notifications','dwaarix_FlatResidents','dwaarix_UsersMaster')
  AND (c.is_identity = 1 OR (c.is_nullable = 0 AND c.default_object_id = 0))
ORDER BY t.name, c.column_id;
