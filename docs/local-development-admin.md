# Local development administrator

Role seeding creates Client and Admin roles only. The legacy `Admin:Email` setting
is ignored and never promotes an account.

From the repository root, in your own interactive terminal:

```sh
dotnet run --project tools/DevelopmentAdmin -- --environment Development
```

The tool reads the application's Development configuration, User Secrets and
environment variables. It permits only a local MySQL `travel_booking_db` target.
It does not start the website or run migrations.

Enter a password and confirmation at the hidden prompts. Passwords must meet the
application's Identity policy (at least eight characters with uppercase,
lowercase, digit and special character). Passwords cannot be passed as arguments
or through pipes. Escape cancels before any account creation.

The fixed account is `admin@travelbooking.com` (Local Administrator). If either
its email or username already exists, the tool stops without changing that
account. It never resets passwords or promotes existing users. New user creation,
Admin role creation if necessary, and role assignment share one transaction.
After saving, the tool verifies that the account exists and has Admin role.

No password belongs in this repository. Do not copy passwords into logs or chat.
Use the existing website's HTTPS `/Login` page to sign in afterward.
