# Сборка из исходников

Для готового приложения используйте [Releases](https://github.com/Kori-Tamashi/LifeTracker/releases). Исходники в main соответствуют продуктовой поставке; инженерная среда и тесты находятся в [develop](https://github.com/Kori-Tamashi/LifeTracker/tree/develop).

Требуются .NET SDK версии из configs/dotnet/global.json и Apple Swift 6 toolchain с macOS 26 SDK.

Из корня checkout:

```sh
export DirectoryBuildPropsPath="$PWD/configs/dotnet/Directory.Build.props"
export DirectoryPackagesPropsPath="$PWD/configs/dotnet/Directory.Packages.props"
(cd configs/dotnet && dotnet build LifeTracker.slnx \
  -p:DirectoryBuildPropsPath="$DirectoryBuildPropsPath" \
  -p:DirectoryPackagesPropsPath="$DirectoryPackagesPropsPath" -p:RestoreLockedMode=true)
swift build --package-path src/bootstrap/macos/LifeTrackerDesktop --configuration release
```

Это собирает исходники Core и native executable. Упаковку подписанного приложения выполняет проверяемый CI инженерной ветки; пользовательский релиз содержит готовое приложение.
