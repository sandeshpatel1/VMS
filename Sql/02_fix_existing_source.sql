-- Optional. Marks the test visit you registered on the website as web + admin instead of WATCHMAN_APP.
USE atmparking;
UPDATE dbo.dwaarix_VisitorRequests SET RequestSource = 'WEB_ADMIN' WHERE VisitorRequestId = 19;
UPDATE dbo.dwaarix_VisitorDecisions SET RequestSource = 'WEB_ADMIN' WHERE VisitorRequestId = 19;
