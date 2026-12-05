# Backup and restore (pilot)

A simple plan for a small database on one SQL Server: a nightly full backup, a differential every 6 hours, 14 days
kept on the server, a copy off the server every day, and a test restore every month. With it you lose at most about
6 hours of data. If that is ever too much, switch to the FULL recovery model with log backups every 15 minutes
(see the end).

Uploaded files (product images and verification documents) are NOT in the database. Back up the two storage folders
(`FileStorage:RootPath`, `PrivateFileStorage:RootPath`, e.g. `D:\JodVyapar\uploads` and `D:\JodVyapar\private`)
on the same schedule (see step 4).

Placeholders: `JodVyapar` (database), `D:\SQLBackups\JodVyapar` (backup folder on the server),
`\\backup-host\jodvyapar` (off-server share). Replace them throughout.

## 1. Recovery model

SIMPLE keeps the log small and needs no log backups. Run once, as an administrator:

```sql
ALTER DATABASE [JodVyapar] SET RECOVERY SIMPLE;
```

## 2. The backup jobs

Create the folder `D:\SQLBackups\JodVyapar` and give the SQL Server service account write access to it.

**SQL Server Standard/Enterprise (SQL Agent):** create two Agent jobs with these steps.

**SQL Server Express (no Agent):** save each block as a `.sql` file and schedule it with Windows Task Scheduler:
`sqlcmd -S . -E -b -i D:\SQLBackups\full.sql` (run as an account that is sysadmin or db_backupoperator).

Full, every night at 01:00:

```sql
DECLARE @file nvarchar(260) = N'D:\SQLBackups\JodVyapar\JodVyapar_FULL_' + FORMAT(SYSDATETIME(), 'yyyyMMdd_HHmm') + N'.bak';
BACKUP DATABASE [JodVyapar] TO DISK = @file WITH COMPRESSION, CHECKSUM, INIT;
RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;
```

Differential, every 6 hours (07:00, 13:00, 19:00):

```sql
DECLARE @file nvarchar(260) = N'D:\SQLBackups\JodVyapar\JodVyapar_DIFF_' + FORMAT(SYSDATETIME(), 'yyyyMMdd_HHmm') + N'.bak';
BACKUP DATABASE [JodVyapar] TO DISK = @file WITH DIFFERENTIAL, COMPRESSION, CHECKSUM, INIT;
```

(SQL Server Express doesn't support `COMPRESSION`: remove it there.)

Delete files older than 14 days. Schedule this PowerShell daily, after the full backup:

```powershell
Get-ChildItem 'D:\SQLBackups\JodVyapar' -Filter *.bak | Where-Object LastWriteTime -lt (Get-Date).AddDays(-14) | Remove-Item
```

## 3. Copy off the server

A backup on the same disk is lost with the server. Every day after the full backup, copy the backup folder (and the
storage folders) to another machine or a share:

```powershell
robocopy D:\SQLBackups\JodVyapar \\backup-host\jodvyapar\sql /MIR /R:2 /W:30 /NP /LOG+:D:\SQLBackups\copy.log
```

`/MIR` mirrors deletions too, so the copy keeps the same 14 days. Keep at least one monthly full backup longer
(e.g. copy the first full of each month to `\\backup-host\jodvyapar\monthly`). An Azure Storage container with
`azcopy sync` works just as well.

## 4. Uploaded files

```powershell
robocopy D:\JodVyapar\uploads \\backup-host\jodvyapar\uploads /MIR /R:2 /W:30 /NP /LOG+:D:\SQLBackups\copy.log
robocopy D:\JodVyapar\private \\backup-host\jodvyapar\private /MIR /R:2 /W:30 /NP /LOG+:D:\SQLBackups\copy.log
```

The `private` folder holds business documents: the backup share must be as restricted as the server (only the
administrators who restore).

## 5. TEST RESTORE (monthly, and before launch)

A backup you have never restored is a hope, not a backup. Restore into a NEW database name, never over the live one.

1. Pick the latest full backup and the latest differential after it from `D:\SQLBackups\JodVyapar` (or from the
   off-server copy, which proves the copy works too).
2. Find the logical file names inside the backup:

   ```sql
   RESTORE FILELISTONLY FROM DISK = N'D:\SQLBackups\JodVyapar\JodVyapar_FULL_20261201_0100.bak';
   ```

   Note the two `LogicalName` values (usually `JodVyapar` and `JodVyapar_log`).
3. Restore the full backup without recovery, then the differential with recovery:

   ```sql
   RESTORE DATABASE [JodVyapar_RestoreTest]
     FROM DISK = N'D:\SQLBackups\JodVyapar\JodVyapar_FULL_20261201_0100.bak'
     WITH MOVE N'JodVyapar' TO N'D:\SQLData\JodVyapar_RestoreTest.mdf',
          MOVE N'JodVyapar_log' TO N'D:\SQLData\JodVyapar_RestoreTest_log.ldf',
          NORECOVERY, CHECKSUM, STATS = 10;

   RESTORE DATABASE [JodVyapar_RestoreTest]
     FROM DISK = N'D:\SQLBackups\JodVyapar\JodVyapar_DIFF_20261201_1900.bak'
     WITH RECOVERY, CHECKSUM, STATS = 10;
   ```

   (No differential since the full? Use `RECOVERY` on the first restore instead.)
4. Check it:

   ```sql
   DBCC CHECKDB ([JodVyapar_RestoreTest]) WITH NO_INFOMSGS;
   SELECT COUNT(*) AS Users FROM [JodVyapar_RestoreTest].dbo.Users;
   SELECT COUNT(*) AS Products FROM [JodVyapar_RestoreTest].dbo.Products;
   SELECT MAX(CreatedAt) AS NewestDeal FROM [JodVyapar_RestoreTest].dbo.Deals;
   ```

   The counts should be close to the live database, and the newest deal no older than the differential.
5. Write down the date, the backup files used, how long it took and the result (a line in a shared log is enough).
6. Drop the test copy: `DROP DATABASE [JodVyapar_RestoreTest];`

## 6. A real restore (after data loss)

1. Stop the API (stop the `JodVyaparApi` app pool) so nothing writes during the restore.
2. Restore over the live database with the same steps as above, but `RESTORE DATABASE [JodVyapar] ... WITH REPLACE`
   (and the original file paths, so no `MOVE` is needed).
3. The app login's database user comes back with the database. If the server is new (the login is missing), run
   `Database\server\CreateAppLogin.sql` again; on the same server, if the login exists but the user is orphaned:
   `ALTER USER [jodvyapar_app] WITH LOGIN = [jodvyapar_app];`
4. Copy the storage folders back from the off-server copy if they were lost.
5. Start the app pool and check `https://<site>/api/v1/health/ready`.

## Later: point-in-time restore

If losing up to 6 hours is too much, switch to the FULL recovery model, keep the nightly full, drop the differential
to daily, and add a log backup every 15 minutes:

```sql
ALTER DATABASE [JodVyapar] SET RECOVERY FULL;
-- then take a full backup straight away, and schedule:
DECLARE @file nvarchar(260) = N'D:\SQLBackups\JodVyapar\JodVyapar_LOG_' + FORMAT(SYSDATETIME(), 'yyyyMMdd_HHmm') + N'.trn';
BACKUP LOG [JodVyapar] TO DISK = @file WITH COMPRESSION, CHECKSUM, INIT;
```

A restore then replays the full, the last differential and every log backup after it (`STOPAT` for a point in time).
On Azure SQL this is built in (see DEPLOYMENT.md, "Azure later").
