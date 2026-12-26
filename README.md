# Lookal: setup and run guide

Lookal is an ASP.NET Core MVC web app that uses PostgreSQL for its database. This guide takes you from a fresh Windows computer to a running site.

## What you need

- Windows 10 or 11
- .NET 9 SDK
- PostgreSQL 17 or later (the installer includes pgAdmin)
- Git
- VS Code (recommended) or Visual Studio 2022

Check the first two tools. The `dotnet` version should start with `9.`:

```powershell
dotnet --version
git --version
```

## 1. Get the code

```powershell
git clone https://github.com/ChelseyRei/Lookal.git
cd Lookal
git checkout dev
```

`dev` holds the shared code. Create your own feature branch from it before you change anything:

```powershell
git checkout -b feature/your-name
```

## 2. Install the EF Core tool

The tool creates database migrations and applies them. Install it once per computer:

```powershell
dotnet tool install --global dotnet-ef --version 9.0.*
```

If it's already installed, update it instead:

```powershell
dotnet tool update --global dotnet-ef --version 9.0.*
```

Confirm it works. The output should start with `9.0`:

```powershell
dotnet ef --version
```

## 3. Install PostgreSQL

1. Download the Windows installer from `https://www.postgresql.org/download/windows/`.
2. Keep these components checked: **PostgreSQL Server**, **pgAdmin 4**, and **Command Line Tools**.
3. Keep the port at `5432`.
4. Set a password for the `postgres` user, and save it in a password manager. You'll need it in step 5.
5. Uncheck **Stack Builder** on the last screen, since the project doesn't need it.

Confirm the service is running:

```powershell
Get-Service postgresql*
```

The status should be `Running`. The service name includes the version, such as `postgresql-x64-19`.

## 4. Create the database

Open **pgAdmin 4**, sign in with the `postgres` password, then right-click **Databases** and choose **Create → Database**. Name it `lookal_local`.

## 5. Save the connection string as a user secret

The database password must never go in a file that's committed to Git. The project reads it from **user secrets**, which are stored in your Windows profile:

```powershell
dotnet user-secrets set "ConnectionStrings:Default" 'Host=localhost;Database=lookal_local;Username=postgres;Password=YOUR_PASSWORD' --project src/Lookal.Web
```

Replace `YOUR_PASSWORD` with the password from step 3. Keep the single quotes, since they stop PowerShell from changing special characters.

To check that the secret was saved, run this. Don't share the output, since it includes the password:

```powershell
dotnet user-secrets list --project src/Lookal.Web
```

If the set command reports `Could not find the global property 'UserSecretsId'`, the project isn't linked to secrets yet. Run `dotnet user-secrets init --project src/Lookal.Web`, then repeat the set command.

## 6. Create the tables

Apply the migrations to `lookal_local`:

```powershell
dotnet ef database update --project src/Lookal.Web
```

It should end with `Done.`. Run this command again after you pull changes that add new files to the `Migrations` folder.

## 7. Trust the local HTTPS certificate

This is needed once per computer, so the browser doesn't show a security warning:

```powershell
dotnet dev-certs https --trust
```

Click **Yes** when Windows asks to install the certificate.

## 8. Run the app

```powershell
dotnet run --project src/Lookal.Web
```

Wait for these lines:

```
Now listening on: https://localhost:<port>
Application started. Press Ctrl+C to shut down.
```

Open `https://localhost:<port>/` in your browser. Guests are sent to the login page.

To rebuild automatically when you save a file, use `dotnet watch` instead:

```powershell
dotnet watch --project src/Lookal.Web
```

Stop the app at any time by pressing `Ctrl + C` in the terminal.

**Visual Studio users:** open `Lookal.sln` and press **F5**. You still need steps 3 to 7 first.

## 9. Try the main flow

1. Go to `/Account/Register` and enter a new mobile number in the format `09XX XXX XXXX`, a date of birth that makes you 18 or older, and a password with at least 8 characters, one letter, and one number.
2. On the code page, enter `123456`. This code works only in the Development environment.
3. On the city page, pick a city, or skip it.
4. On the ID page, click through the upload step.
5. You land on **Nearby requests**.
6. Open **Profile** and click **Log out**.
7. Log in with the mobile number and password you registered.

## Current limits

These items are intentionally scoped to localhost development or deferred for future work:

- **SMS OTP verification** uses a development stub (`DevelopmentOtpService`). Only `123456` works in Development, and running outside Development requires registering a live `IOtpService` provider.
- **Private ID and selfie uploads** are validated (JPG/PNG magic bytes, 5 MB max) and stored locally outside `wwwroot` under `src/Lookal.Web/App_Data/private-uploads/` (unencrypted local disk rather than cloud object storage).
- **Notifications and task chat** are persisted in PostgreSQL and delivered via server-rendered pages rather than real-time WebSockets/SignalR or FCM push notifications.
- **Payments** are cash-on-completion with dual confirmation; online payment gateways (GCash/Maya) are out of scope.
- **Password reset** is not included in this version.

## Project layout

| Folder | Purpose |
|---|---|
| `Controllers/` | Receives browser requests and chooses the response. |
| `Models/` | Entities that map to database tables, such as `ApplicationUser`. |
| `ViewModels/` | Form data and its validation rules. |
| `Views/` | Razor pages (`.cshtml`) that build the HTML. |
| `Services/` | Business logic, such as account creation and phone number checks. |
| `Data/` | `AppDbContext`, which maps classes to tables. |
| `Migrations/` | Database change history generated by EF Core. Don't edit these by hand. |
| `wwwroot/` | Files the browser downloads directly: CSS, images, and libraries. |

## Working with Git

1. Before a new task, update `dev` and your feature branch:

   ```powershell
   git checkout dev
   git pull --ff-only origin dev
   git checkout feature/your-name
   git merge --ff-only origin/dev
   ```

2. Commit your work to your feature branch and push it:

   ```powershell
   git add .
   git status
   git commit -m "Describe the change"
   git push
   ```

3. Open a pull request on GitHub from your feature branch into `dev`. A teammate reviews it and merges it.

Don't merge feature branches locally into `dev`, and don't use `git push --force` on shared branches.

## Troubleshooting

| Message or problem | What to do |
|---|---|
| `password authentication failed for user "postgres"` | The password in your secret doesn't match PostgreSQL. See the README section "Troubleshooting: PostgreSQL password errors". |
| `The ConnectionString property has not been initialized` | The secret is missing. Run the command in step 5. |
| `connection refused` or `Failed to connect to 127.0.0.1:5432` | The PostgreSQL service isn't running. Run `Start-Service postgresql-x64-19`, using your version's service name. |
| `database "lookal_local" does not exist` | Create the database in step 4. |
| `dotnet ef` is not recognized | Repeat step 2, then close and reopen the terminal. |
| `address already in use` | Another copy of the app is still running. Stop it with `Ctrl + C`, or stop all `dotnet` processes. |
| The browser shows a certificate warning | Repeat step 7, then restart the app. |
| The page has no styles | Press `Ctrl + F5`. In the browser's Network tab, check that `lookal.css` returns `200`. |
| A `.cshtml` change doesn't appear | Stop the app and run `dotnet run` again, or use `dotnet watch`. |
| `Name resolution of github.com failed` when pushing | Your DNS can't find GitHub. Turn off any VPN or web filter, or try another network. |

## Don'ts

- Don't commit `bin/`, `obj/`, passwords, or uploaded ID or selfie files.
- Don't put the database password in `appsettings.json`.
- Don't copy another developer's user secrets. Each person sets their own.


# Lookal

<!-- DB CONNECTION TROUBLESHOOT -->
## Troubleshooting: PostgreSQL password errors

Use this section when you see any of these:

- `PostgresException 28P01: password authentication failed for user "postgres"`
- `psql: FATAL: password authentication failed for user "postgres"`
- pgAdmin rejects the password

The server is running, but it doesn't accept the password the app or pgAdmin is using.

### Causes

- The server password changed, for example after a reinstall, but your user secret still has the old one.
- pgAdmin has an outdated saved password.
- An edit to `pg_hba.conf` didn't save.

A `connection refused` error means something else: the PostgreSQL service isn't running. Start it with:

```powershell
Start-Service postgresql-x64-19
```

### 1. Check the basics

Confirm the service is running:

```powershell
Get-Service postgresql*
```

Confirm the port accepts connections:

```powershell
Test-NetConnection -ComputerName localhost -Port 5432
```

Look for `TcpTestSucceeded : True`.

### 2. Compare the passwords

Test the server password directly. Type the password when prompted; the characters won't show:

```powershell
& "C:\Program Files\PostgreSQL\19\bin\psql.exe" -U postgres -h localhost -d postgres
```

- `postgres=#` means the password works. Type `\q` to exit, then go to step 4.
- `password authentication failed` means the server password doesn't match. Go to step 3.

Check the password the app uses. Don't share this output, because it shows the password:

```powershell
dotnet user-secrets list --project src/Lookal.Web
```

### 3. Reset the server password to match the secret

Run this in PowerShell as Administrator. Replace `YOUR_SECRET_PASSWORD` with the value after `Password=`. Don't use single quotes in the password.

The script temporarily allows local connections without a password, sets the password, and restores the password check, even if an earlier step fails.

```powershell
$pgBin       = "C:\Program Files\PostgreSQL\19\bin"
$hba         = "C:\Program Files\PostgreSQL\19\data\pg_hba.conf"
$service     = "postgresql-x64-19"
$newPassword = "YOUR_SECRET_PASSWORD"

Copy-Item $hba "${hba}.bak" -Force

try {
    (Get-Content $hba) `
        -replace '(host\s+all\s+all\s+127\.0\.0\.1/32\s+)scram-sha-256', '$1trust' `
        -replace '(host\s+all\s+all\s+::1/128\s+)scram-sha-256', '$1trust' |
        Set-Content $hba

    Restart-Service $service
    & "$pgBin\psql.exe" -U postgres -h localhost -d postgres -c "ALTER USER postgres WITH PASSWORD '$newPassword';"
}
finally {
    (Get-Content $hba) `
        -replace '(host\s+all\s+all\s+127\.0\.0\.1/32\s+)trust', '$1scram-sha-256' `
        -replace '(host\s+all\s+all\s+::1/128\s+)trust', '$1scram-sha-256' |
        Set-Content $hba

    Restart-Service $service
    Write-Host "pg_hba.conf restored and service restarted."
}
```

Expected output: `ALTER ROLE`, then `pg_hba.conf restored and service restarted.`

Before running the script, confirm both local rules say `scram-sha-256`:

```powershell
Select-String -Path "C:\Program Files\PostgreSQL\19\data\pg_hba.conf" -Pattern "^host"
```

If the script fails at `ALTER ROLE` with `password authentication failed`, the rules weren't changed. Check the output of the command above.

Don't save the script with your real password in it. Clear the value after you run it.

Then repeat the test from step 2.

### 4. Fix the app or pgAdmin

If psql accepts the password but the app still fails:

1. Stop the app with `Ctrl + C`.
2. Confirm `appsettings.json` contains no real password. The connection string belongs only in user secrets.
3. Start the app again. A running copy doesn't read changed secrets.

If pgAdmin fails, right-click the server, choose **Disconnect Server**, then connect again and enter the password. To save it, open **Properties → Connection**, enter the correct password, and check **Save Password**.

### 5. Use a new password instead (optional)

Use this only if you don't need to keep the existing password.

1. Choose a new password with no single quotes.
2. Run the step 3 script with `$newPassword` set to the new value.
3. Update the secret:

```powershell
dotnet user-secrets set "ConnectionStrings:Default" 'Host=localhost;Database=lookal_local;Username=postgres;Password=YOUR_NEW_PASSWORD' --project src/Lookal.Web
```

4. Update the password saved in pgAdmin.
5. Restart the app.

### Prevention

- Save the `postgres` password in a password manager when you install PostgreSQL.
- Before reinstalling PostgreSQL, write down the password and make sure your secret matches it.
- Test with psql before running the app. This separates a server problem from an app problem.
- After any change to `pg_hba.conf`, confirm both local rules say `scram-sha-256`.
- Each teammate sets their own local password and secret. Secrets never go into Git.

### Common mistakes

- Editing `pg_hba.conf` in Notepad without administrator rights. The save can fail silently, so use the script.
- Leaving `trust` in place. It lets anyone on your computer connect without a password.
- Blaming the app's code for a password error. The server rejects the password before the app's code runs.
- Putting special characters in the password without checking how PowerShell handles them.

## Database Migration Note

After pulling new database migrations (including `AddUserCommunityFkAndCommunityNameIndex` and `HardenConstraintsConcurrencyAndReportNotes`), apply them to your local PostgreSQL database before running the app:

```powershell
dotnet ef database update --project src/Lookal.Web
```
