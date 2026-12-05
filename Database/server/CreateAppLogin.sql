/*
    JodVyapar - server/CreateAppLogin.sql
    Creates the least-privilege SQL login the API connects with. Run ONCE per server, by an administrator, in SQLCMD
    mode, AFTER the numbered schema scripts. Not a numbered script: schema changes are never run by the app's login.

    Variables (SSMS: Query > SQLCMD Mode, then :setvar lines at the top; or sqlcmd -v):
        DatabaseName   the JodVyapar database, e.g. JodVyapar
        AppLogin       the login to create, e.g. jodvyapar_app
        AppPassword    a long random password (put it only in the server's connection string)

    The login gets, in that database only:
        db_datareader, db_datawriter   read and change rows (the API, the admin seeding and the hourly jobs)
        EXECUTE                        stored procedures and functions (none today; kept for later)
    and nothing else: no db_owner, no ALTER/CREATE/DROP, no access to other databases.

    Windows authentication instead (SQL Server on the same machine or domain): replace the CREATE LOGIN line with
        CREATE LOGIN [IIS APPPOOL\JodVyaparApi] FROM WINDOWS;
    use that name as AppLogin, and use "Trusted_Connection=True" in the connection string (no password).

    Checked on a copy of the schema: as this login, inserting a deal (its number comes from the sequence through the
    column default, which needs no extra grant), updating and deleting rows and logging activity work; CREATE TABLE
    and ALTER TABLE are refused.

    Idempotent: safe to run again (e.g. after adding a sequence or procedure in a later script).
    To change the password later: ALTER LOGIN [jodvyapar_app] WITH PASSWORD = N'...';
*/
:on error exit
SET NOCOUNT ON;

USE [master];
GO

IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$(AppLogin)')
BEGIN
    CREATE LOGIN [$(AppLogin)] WITH PASSWORD = N'$(AppPassword)', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$(DatabaseName)];
    PRINT N'Created login $(AppLogin).';
END
ELSE
    PRINT N'Login $(AppLogin) already exists (password unchanged).';
GO

USE [$(DatabaseName)];
GO

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$(AppLogin)')
    CREATE USER [$(AppLogin)] FOR LOGIN [$(AppLogin)] WITH DEFAULT_SCHEMA = dbo;

ALTER ROLE db_datareader ADD MEMBER [$(AppLogin)];
ALTER ROLE db_datawriter ADD MEMBER [$(AppLogin)];
GRANT EXECUTE TO [$(AppLogin)];

-- Never more than that: fail loudly if the user is (still) in a powerful role.
IF EXISTS (
    SELECT 1
    FROM sys.database_role_members m
    JOIN sys.database_principals r ON r.principal_id = m.role_principal_id
    JOIN sys.database_principals u ON u.principal_id = m.member_principal_id
    WHERE u.name = N'$(AppLogin)' AND r.name IN (N'db_owner', N'db_ddladmin', N'db_securityadmin', N'db_accessadmin'))
BEGIN
    RAISERROR(N'$(AppLogin) is in db_owner, db_ddladmin, db_securityadmin or db_accessadmin. Remove it from those roles: the app must not change the schema.', 16, 1);
END;

PRINT N'$(AppLogin) can read and write data in $(DatabaseName), and nothing more.';
GO
