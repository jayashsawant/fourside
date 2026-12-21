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
