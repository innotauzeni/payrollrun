# Payroll mobile app

Self-service for employees and approvals for managers and payroll approvers. It talks to the same API as the web console, with the same permissions.

| Who | Tabs |
|---|---|
| Employee (self-service) | Home, Payslips (with PDF), Leave, Requests |
| Line manager | Team leave approval on the Leave tab |
| Payroll approver | Approvals: submitted runs, approve or send back |

## Run

```
flutter pub get
flutter run
```

On the sign-in screen enter the API's address:

| Where the app runs | Address |
|---|---|
| Android emulator, API on this computer | `http://10.0.2.2:5230` |
| A phone on the same Wi-Fi | `http://<computer's address>:5230`, with the API started with `ASPNETCORE_URLS=http://0.0.0.0:5230` |
| Production | `https://your-address` |

Plain `http` is accepted only for a private network address, and Android allows it in debug builds only. A release build needs `https`.

## Test

```
flutter analyze
flutter test
```

`test/live_test.dart` runs against a real API when `--dart-define=PAYROLL_URL=...` and the accounts it names are given; otherwise it is skipped.

## Before publishing
* Choose the application id (now `zw.co.payroll.payroll_app`), icon and signing key.
* iOS has to be built on a Mac and has not been tried.
* Not built: push notifications, fingerprint unlock, offline viewing, other approvals (employee requests are decided in the web console).
