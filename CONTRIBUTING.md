# Contributing

Use .NET 10 and Windows 11 for desktop work. Keep Android command construction and transfer logic in `EasyDeX.Core`. Use `ProcessStartInfo.ArgumentList` for PC arguments and `Paths.Quote` for Android paths. Keep paired-device details, binaries and test captures out of Git.

Run `dotnet build EasyDeX.sln -c Release` and `dotnet test tests/EasyDeX.Tests` before submitting. Document the relevant checks from [the hardware matrix](docs/validation.md).
