# JodVyapar deployment runbook (IIS, closed pilot)

How to put JodVyapar on one Windows Server with IIS and SQL Server, update it, and roll it back. Placeholders:
`jodvyapar.com` (site address), `D:\JodVyapar` (data root), `JodVyapar` (database), `jodvyapar_app` (app login).
Replace them throughout.

The app is configured only through settings (environment variables or a server-only file), so the same build runs on
IIS today and on Azure later.

## 0. Layout

**Recommended: one site, API as an application at `/api`.**

```
https://jodvyapar.com/            Angular (site root)      D:\JodVyapar\web      app pool JodVyaparWeb
https://jodvyapar.com/api/...     API (IIS application)    D:\JodVyapar\api      app pool JodVyaparApi
D:\JodVyapar\uploads              product images           (FileStorage:RootPath)
D:\JodVyapar\private              verification documents   (PrivateFileStorage:RootPath)
D:\JodVyapar\logs                 API logs                 (Logs:Folder)
D:\JodVyapar\releases             zipped earlier versions, for rollback
```

Same origin, so the browser sends no CORS preflight, one certificate covers everything, and the Angular build already
calls the relative `/api/v1`. The API puts the `/api` prefix that IIS strips back on the path itself
(`UseFullRequestPath`), so routes need no change.

**Shared hosting (layout C, what jodvyapar.com runs on today):** one site, the Angular files in the site root and the
API in an `api\` subfolder, started by the root `web.config`. See section 11; the rest of this runbook assumes A.

**Alternative: separate subdomains** (`jodvyapar.com` for the app, `api.jodvyapar.com` for the API, two IIS sites):
- In `JodVyapar.web/src/environments/environment.ts` set `apiBaseUrl: 'https://api.jodvyapar.com/api/v1'` (the one
  place the URL lives) and rebuild.
- API setting `Cors__AllowedOrigins__0=https://jodvyapar.com` (and `__1=https://www.jodvyapar.com`). The browser then
  sends a preflight for every API call.
- Copy `JodVyapar.web/deploy/web.config` into the Angular site. Its "not /api" condition never matches there.
- Two certificates (or one wildcard).

Use the alternative only if the API must scale or move separately.

The folders under `D:\JodVyapar` other than `web` and `api` are never touched by an update, so uploads and logs
survive every release.

## 1. Server prerequisites (once)

1. **IIS** (Server Manager > Add Roles and Features > Web Server (IIS)) with Static Content, Default Document, HTTP
   Errors, HTTP Redirection, Request Filtering and Static Content Compression. Or in PowerShell:
   `Install-WindowsFeature Web-Server,Web-Static-Content,Web-Default-Doc,Web-Http-Errors,Web-Http-Redirect,Web-Filtering,Web-Stat-Compression,Web-Mgmt-Console`
2. **URL Rewrite module 2.1** (https://www.iis.net/downloads/microsoft/url-rewrite). The Angular `web.config` needs it.
3. **ASP.NET Core Hosting Bundle for .NET 8** (latest 8.0.x, from https://dotnet.microsoft.com/download/dotnet/8.0,
   "Hosting Bundle"). Install it after IIS, then run `iisreset`. (.NET 8 support ends in November 2026: plan the move
   to .NET 10 and install its bundle then.)
4. **Certificate**: a certificate for `jodvyapar.com` (and `www.`) in the machine's Personal store. win-acme
   (https://www.win-acme.com) issues and renews Let's Encrypt certificates for IIS.
5. **SQL Server** (Express is enough for the pilot) reachable from the server, with an administrator login for running
   scripts.
6. Folders: create `D:\JodVyapar\web`, `api`, `uploads`, `private`, `logs`, `releases`.

## 2. Database (once, then per release with new scripts)

As an **administrator** login (never the app's login), in SSMS or sqlcmd:

1. `CREATE DATABASE [JodVyapar];`
2. Run the numbered scripts in `Database/` in order: `01` to `09` (see Database/README.md). Never `99_DropAll.sql`,
   never anything in `Database/demo/` on a pilot server.
3. Create the app login (least privilege: read and write data only):

   ```powershell
   sqlcmd -S <sql-server> -E -C -b -v DatabaseName="JodVyapar" AppLogin="jodvyapar_app" AppPassword="<long random password>" -i Database\server\CreateAppLogin.sql
   ```

   For Windows authentication instead, see the header of `CreateAppLogin.sql`.
4. Set up backups now, not later: `Database/Backup-and-restore.md`.

## 3. Build (on your machine or a build server)

```powershell
# API: publish the PROJECT file (publishing the folder picks up the .sln and copies the test project too).
dotnet publish JodVyapar.api\JodVyapar.api.csproj -c Release -o out\api

# Angular (no source maps; output includes robots.txt and sitemap.xml, NOT a web.config)
cd JodVyapar.web
npm ci
npx ng build --configuration production
# -> JodVyapar.web\dist\JodVyapar.web\browser
```

`out\api` holds a `web.config` for the ASP.NET Core Module (in-process hosting) and `appsettings.json` only. The
development and example settings are never published.

For layouts A and B, copy `JodVyapar.web\deploy\web.config` into the Angular site folder once (and again only if it
changes). It is kept out of the build output so a copy of the build can never overwrite a site's own `web.config`.

## 4. IIS site and app pools (once)

1. **App pools** (IIS Manager > Application Pools > Add):
   - `JodVyaparWeb`: .NET CLR version **No Managed Code**, Integrated.
   - `JodVyaparApi`: **No Managed Code**, Integrated. Advanced Settings: Identity `ApplicationPoolIdentity` (the
     identity is `IIS APPPOOL\JodVyaparApi`), Start Mode `AlwaysRunning`, Idle Time-out `0` (so the hourly jobs keep
     running).
2. **Site**: Sites > Add Website: name `JodVyapar`, pool `JodVyaparWeb`, physical path `D:\JodVyapar\web`, binding
   https 443 with the certificate and host name `jodvyapar.com` (add `www.jodvyapar.com` too), plus an http 80
   binding (the `web.config` redirects it to https).
3. **API application**: right-click the site > Add Application: alias `api`, pool `JodVyaparApi`, physical path
   `D:\JodVyapar\api`.
4. **Permissions** (the API's identity writes only where it must):

   ```powershell
   icacls D:\JodVyapar\api      /grant "IIS APPPOOL\JodVyaparApi:(OI)(CI)RX"
   icacls D:\JodVyapar\uploads  /grant "IIS APPPOOL\JodVyaparApi:(OI)(CI)M"
   icacls D:\JodVyapar\private  /grant "IIS APPPOOL\JodVyaparApi:(OI)(CI)M"
   icacls D:\JodVyapar\logs     /grant "IIS APPPOOL\JodVyaparApi:(OI)(CI)M"
   icacls D:\JodVyapar\web      /grant "IIS APPPOOL\JodVyaparWeb:(OI)(CI)RX"
   ```

   `D:\JodVyapar\private` must not be readable by the web pool, nor reachable by any URL (it isn't under a site).
5. **Request size**: uploads are at most 5 MB per file. IIS allows about 28.6 MB by default, so nothing to change.

## 5. Settings (environment variables on the API app pool)

Settings that aren't in `appsettings.json` come from environment variables on the `JodVyaparApi` pool. They live in
IIS's own configuration, outside the site folders, so an update never overwrites them. Set each with `appcmd`
(elevated PowerShell), one per setting (`__` stands for `:` in a setting name):

```powershell
$appcmd = "$env:windir\system32\inetsrv\appcmd.exe"
function Set-ApiSetting($name, $value) {
  & $appcmd set config -section:system.applicationHost/applicationPools "/-[name='JodVyaparApi'].environmentVariables.[name='$name']" /commit:apphost 2>$null | Out-Null
  & $appcmd set config -section:system.applicationHost/applicationPools "/+[name='JodVyaparApi'].environmentVariables.[name='$name',value='$value']" /commit:apphost
}

Set-ApiSetting ASPNETCORE_ENVIRONMENT Production
Set-ApiSetting ConnectionStrings__Default "Server=<sql-server>;Database=JodVyapar;User Id=jodvyapar_app;Password=<app-password>;Encrypt=True;TrustServerCertificate=True"
Set-ApiSetting Jwt__Key "<random, 32+ characters>"
Set-ApiSetting Otp__HmacKey "<another random value, 32+ characters>"
Set-ApiSetting Email__Smtp__Host "<smtp-host>"
Set-ApiSetting Email__Smtp__Username "support@jodvyapar.com"
Set-ApiSetting Email__Smtp__Password "<smtp-password>"
Set-ApiSetting Email__Smtp__FromAddress "support@jodvyapar.com"
Set-ApiSetting App__WebBaseUrl "https://jodvyapar.com"
Set-ApiSetting App__SupportEmail "support@jodvyapar.com"
Set-ApiSetting Cors__AllowedOrigins__0 "https://jodvyapar.com"
Set-ApiSetting Cors__AllowedOrigins__1 "https://www.jodvyapar.com"
Set-ApiSetting FileStorage__RootPath "D:\JodVyapar\uploads"
Set-ApiSetting PrivateFileStorage__RootPath "D:\JodVyapar\private"
Set-ApiSetting Logs__Folder "D:\JodVyapar\logs"
```

Random keys: `[Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }) -as [byte[]])`.
Changing `Jwt__Key` signs everyone out. Changing `Otp__HmacKey` voids codes already sent (10-minute life, harmless).

Then recycle the pool: `& $appcmd recycle apppool /apppool.name:JodVyaparApi`.

**Alternative:** copy `JodVyapar.api/appsettings.Production.example.json` to `D:\JodVyapar\api\appsettings.Production.json`
on the server and fill it in. It is git-ignored and never published. Give it `icacls ... /inheritance:r` with only
Administrators and `IIS APPPOOL\JodVyaparApi:(R)`, and keep a copy outside `api`, because a clean redeploy deletes it.

**Startup check:** outside Development the API refuses to start, and lists every missing or placeholder setting, if
any of these is wrong:
- the connection string, the JWT key or the code key (keys need 32+ characters);
- the SMTP host, user, password or sender;
- `App:WebBaseUrl` or the CORS origins (https only, not localhost);
- the two storage folders (set, different from each other, neither inside the other, and not the API folder itself).

**Shared hosting** (no folder outside the website): storage may be a subfolder of the API folder, e.g.
`"FileStorage": { "RootPath": "App_Data/uploads" }` and `"PrivateFileStorage": { "RootPath": "App_Data/private" }`
(relative paths are resolved against the API folder). No URL reaches it, and IIS blocks `App_Data` too. The API then
logs a startup warning. When updating, never delete or replace `App_Data`: copy the new build over the folder (for Web
Deploy, untick "Remove additional files at destination"), or the uploads are lost. Back up `App_Data` with the
database.

The message is in the Windows Event Log (Application, source "IIS AspNetCore Module V2"). For more detail,
temporarily set `stdoutLogEnabled="true"` in `D:\JodVyapar\api\web.config` (logs go to `.\logs\stdout`). Set it back
afterwards.

**Behind another proxy** (ARR, a load balancer): add its address so the API trusts its `X-Forwarded-For` (real client
IPs for rate limits and logs): `Set-ApiSetting ReverseProxy__KnownProxies__0 "10.0.0.4"`. Plain IIS needs nothing: IIS
in-process hosting passes the client IP already.

**Rate limits** (per client IP, per minute) are settings too: `RateLimiting__Auth__PermitLimit` (20),
`RateLimiting__DealWrites__PermitLimit` (60), `RateLimiting__Public__PermitLimit` (60), each with `WindowSeconds`.

## 6. First deployment

1. Copy `out\api\*` to `D:\JodVyapar\api` and `JodVyapar.web\dist\JodVyapar.web\browser\*` to `D:\JodVyapar\web`.
2. Start both app pools, then browse `https://jodvyapar.com/api/v1/health/ready`. It should return
   `{"status":"Healthy","database":"Ok","fileStorage":"Ok","privateFileStorage":"Ok"}`. A `Failed` entry names the
   part to fix; the reason is in `D:\JodVyapar\logs\jodvyapar-<date>.log`.
3. **First Admin**: register on the site normally (as Buyer or Seller), verify the email, then grant Admin with the
   SQL in Database/README.md, "Make a user an Admin" (run as the administrator login). Sign out and in again.
   `AdminSeed` stays empty in production.
4. Run the smoke test (section 8).

## 7. Updating (each release)

1. Build as in section 3.
2. Database first: run any new numbered scripts as the administrator login (Database/README.md says which). They are
   additive and idempotent. If the new scripts add a sequence or procedure, run `CreateAppLogin.sql` again.
3. Keep the current release for rollback:
   `Compress-Archive D:\JodVyapar\api,D:\JodVyapar\web D:\JodVyapar\releases\jodvyapar-$(Get-Date -Format yyyyMMdd-HHmm).zip`
4. Take the API offline briefly: copy `app_offline.htm` (any short "Back in a minute" page) into `D:\JodVyapar\api`.
   IIS stops the app and releases its files.
5. Copy the new files over `D:\JodVyapar\api` (except `app_offline.htm`) and `D:\JodVyapar\web`. Copy with
   `robocopy out\api D:\JodVyapar\api /E /XF appsettings.Production.json app_offline.htm`, not a delete and recreate,
   so a server-only settings file survives. Uploads and logs are outside these folders and are never touched.
6. Delete `D:\JodVyapar\api\app_offline.htm`, then check `/api/v1/health/ready` and run a short smoke test.

`index.html` is never cached and the bundles have new hashed names, so users get the new version on their next page
load.

## 8. Smoke test

- [ ] `GET /api/v1/health` returns 200 `{"status":"Healthy"}`, and `GET /api/v1/health/ready` returns 200 with every
  check `Ok`.
- [ ] `http://jodvyapar.com` redirects to `https://`, and a deep link (`/browse`, `/deals`) loads the app, not a 404.
- [ ] Register a new Buyer (with Privacy and Terms linked on the form). The verification email arrives (check spam,
  SPF/DKIM). Verify, then sign in.
- [ ] Register a Seller on another email, add a product with a photo. The photo shows.
- [ ] As the Buyer: search for it and request a quote.
- [ ] As the Seller: counter. As the Buyer: accept. Both see "Finalized", the contact details and the PDF summary.
  Before finalizing, neither saw a name, company, email or phone.
- [ ] As Admin: Overview shows the new registrations, the deal and its metrics. The Users list shows both accounts.
- [ ] Signed out: the landing page and `/browse` work, and Request quote asks you to sign in.
- [ ] `D:\JodVyapar\logs` has today's file, with lines like `(0HN...:00000001)`: the request id that error responses
  show as `requestId`.

## 9. Rollback

- **App only** (the release is broken, the database is fine): add `app_offline.htm`, unzip the previous file from
  `D:\JodVyapar\releases` over `api` and `web`, remove `app_offline.htm`. The numbered scripts only add, so the
  previous app runs on the newer schema.
- **Data** (a script or bug damaged data): restore the database as in Database/Backup-and-restore.md, section 6, then
  roll the app back to the release that matches it.

## 10. Launch checklist

- [ ] Privacy Policy and Terms pages exist, are reviewed, and are linked from Register (they are: `/legal/privacy`,
  `/legal/terms`).
- [ ] Consent wording on Register reviewed.
- [ ] SPF and DKIM (and ideally DMARC) set for the sending domain `jodvyapar.com`, and a test email lands in the inbox,
  not spam.
- [ ] A test restore done and written down (Database/Backup-and-restore.md, section 5). Off-server copies running.
- [ ] An uptime check (UptimeRobot, Azure Monitor, ...) on `https://jodvyapar.com/api/v1/health/ready` every 5 minutes,
  alerting you by email or SMS.
- [ ] The support contact shows on the suspension message (`App__SupportEmail`) and in the site footer.
- [ ] `robots.txt` and `sitemap.xml` use the real address (they say `https://jodvyapar.com`; change them if not).
- [ ] No demo data on the server (`Database/demo/` never run there), and `AdminSeed` empty.
- [ ] QuestPDF Community licence still applies (company under USD 1M annual revenue).

## 11. Shared hosting (layout C)

What the live site uses: a hosting control panel (Plesk), one site folder, no Remote Desktop and no folder outside
the site.

```
<site root>\               Angular build + YOUR web.config (rewrite rules + the aspNetCore element)
<site root>\api\           API publish output + its own web.config (from dotnet publish)
<site root>\api\App_Data\  uploads and private documents (or the site root's App_Data, see below)
<site root>\logs\          stdout, startup-error and API logs
```

Rules for this layout:

1. **Publish without the .exe** (hosts often block uploading it):
   `dotnet publish JodVyapar.api\JodVyapar.api.csproj -c Release -p:UseAppHost=false -o <deploy copy>\api`.
   Then `api\web.config` starts `dotnet .\JodVyapar.api.dll`. Upload the whole folder, including `runtimes\` (QuestPDF's
   native library) and `QuestPDF.dll`.
2. **Never upload `JodVyapar.web\deploy\web.config`.** The site root's own `web.config` (rewrite rules for Angular and
   `/api`, plus the `aspNetCore` element) must stay. Exactly two `web.config` files: the site root and `api\`. A
   second copy of rewrite rules anywhere fails every `/api` request with **500.50, error 183** (duplicate rule
   names, compared without case), before the API runs: nothing is logged.
3. **Settings in `appsettings.Production.json`**, not `appsettings.json` (every publish overwrites that). Put it in
   the folder the API reads settings from (its working folder; if unsure, put the same file in both the site root and
   `api\`). Storage may be `App_Data/uploads` and `App_Data/private` (relative to that folder).
4. **Update** = upload the new `api\` files over the old ones (don't delete the folder: `App_Data` holds the uploads),
   then upload the Angular files to the site root, skipping nothing but never adding a `web.config`.
5. **Database scripts** run from SSMS with the hosting company's SQL login, before uploading a build that needs them.
6. **When something fails:** the IIS log (control panel > Logs) shows the status and substatus:
   - `500.50`: rewrite configuration. Look for an extra `web.config` or duplicate rule names.
   - `500.30`: the API failed to start. Read `logs\startup-error-*.txt` (site root or `api\logs`).
   - `500.0` or `500.3x`: the runtime or the hosting module.
   - A JSON body with `requestId`: an error inside the API. Find that id in `logs\jodvyapar-<date>.log`.

## 12. Azure later (not implemented)

| Here (IIS) | Azure |
|---|---|
| IIS site + app pools | App Service (Windows or Linux) for the API, plus Static Web Apps or App Service for Angular |
| App pool environment variables | App Service > Configuration > Application settings (same names, `__` for `:`) |
| Secrets in settings | Azure Key Vault, referenced from App Service settings (`@Microsoft.KeyVault(...)`) with a managed identity |
| `D:\JodVyapar\uploads` behind `IFileStorage` | Azure Blob Storage: a new `IFileStorage` implementation, registered in Program.cs |
| `D:\JodVyapar\private` behind `IPrivateFileStorage` | A private Blob container (no public access) |
| SQL Server + backup jobs | Azure SQL Database: automatic backups and point-in-time restore built in |
| `CreateAppLogin.sql` | A contained database user for the App Service managed identity, same roles |
| Serilog files in `D:\JodVyapar\logs` | Application Insights (Serilog sink or the App Insights SDK) |
| Uptime check on `/health/ready` | App Service Health check plus an Application Insights availability test |
| `ReverseProxy` settings | Needed behind Front Door / Application Gateway: add their ranges to `ReverseProxy:KnownNetworks` |
| Hourly jobs in the API process | Still fine on one instance; with several, add job locking first |
