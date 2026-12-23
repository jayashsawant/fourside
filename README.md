# Fourside

The React frontend in `frontend/` and ASP.NET Core API in `Api/` deploy together.
The root Dockerfile builds both stages and serves one HTTPS origin. Tests are
in `Tests/`. GitHub Actions tests the solution and builds the final image on
every push to main and on pull requests. Render watches main after checks pass.

## Release procedure

Use the original sibling development repositories and commit changes in each.
From auction_backend run `./scripts/Publish-Fourside.ps1` to check the release
or `./scripts/Publish-Fourside.ps1 -Push -Message 'Describe the change'` to
push it. The script stops if the GitHub branch was edited independently.

Apply reviewed EF Core migrations to the production database separately before
a release that needs them. Use the direct owner connection for migrations only.
Grant the application role access to new application tables and sequences.
Production uses the restricted Neon login. Never put passwords in this repository.
Configure ConnectionStrings__Default, Admin__Email, Admin__Password and Jwt__Key
in Render. The admin password seeds the first account only. Leave VITE_API_URL
unset so API calls and both SignalR hubs use the site origin.

Verify /healthz, /api/public/settings, /login, the dashboard after a reload,
and both live hubs after deployment. Registration should remain closed until
fees and payment details have been checked. Avoid releases during live bidding
or scoring. On deployment failure restore the last compatible Render build.

## Password recovery

### Browser sessions

Apply the additive DeviceActivity migration before deploying. Existing
refresh cookies obtain a session-bound access token on renewal. Each
login has independent logout. Manage devices is available at /devices.
Account-wide logout and password resets invalidate all sessions.

### Password recovery

For Gmail, enable Gmail API in the sender's Google Cloud project. Authorize
only gmail.send with offline access. Set the private Render variable
Mail__GmailCredentials to one compact JSON object containing from (the
authorized mailbox), client_id, client_secret and refresh_token. Use the
same Google OAuth client for consent and refresh. A downloaded Google
client file by itself is insufficient. Never commit credentials or place
them in browser settings. Save and deploy the environment change.

Gmail takes precedence while this setting is present. Invalid Gmail
configuration or failed delivery never resends through another provider.
Remove the setting to use Mail__BrevoApiKey with Mail__From, or configure
Mail__Host, Mail__User, Mail__Password and Mail__From for STARTTLS on hosts
with SMTP access. Mail__Port defaults to 587. Render supplies RENDER_EXTERNAL_URL.
For a custom domain set Mail__WebUrl to the public HTTPS origin.

Reset links expire after 30 minutes and become invalid after use. The web
service sends messages in the background. Check Render logs for provider
acceptance or rejection. Check the recipient mailbox for delivery.
A generic success response protects account privacy. Test without real
addresses using Tests/RecoveryMailTests.cs. Production stores its ASP.NET
Data Protection key ring in PostgreSQL so links survive host restarts.
Restrict DataProtectionKeys to the application and database administrators.
