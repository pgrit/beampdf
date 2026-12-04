default: appimage

appimage:
  ./Deploy/appimage.sh

run:
  dotnet run --project ./beampdf/beampdf.csproj

build:
  dotnet build
