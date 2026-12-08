# Current authentication setup

Use the existing current-schema IBDAA database and a private `appsettings.json` with one `ConnectionStrings:AtelierDb` setting. Do not commit secrets. Use HTTPS.

Log in at `/FreshAuth/Login` with an existing authorized account. Staff management uses the current authenticated workflow. Permission changes, disabled accounts and password changes invalidate old sessions. Passwords are hashed; login and writes retain CSRF protection, lockout and access checks.

There is no legacy administrator bootstrap command or alternative authentication mode in the installed application. The isolated test-only owner bootstrap is not a production provisioning procedure. Do not use the CI fixtures on a deployed database.

Preserve the existing national-ID encryption key. Missing or invalid keys disable national-ID writes rather than bypassing encryption. SQL credentials determine actual database privileges; a restricted runtime login is recommended. The current application does not automatically change database schema or credentials.

See [README](../README.md) for current run and publish instructions.
