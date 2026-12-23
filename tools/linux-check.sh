#!/usr/bin/env bash
# Compiles the app's C# on Linux (no XAML pages, no packaging), to catch compile errors before a Windows CI run.
# It does not run the app. Usage: tools/linux-check.sh [extra msbuild arguments, e.g. -p:Store=true]
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
work="${SQUAGLE_CHECK_DIR:-${TMPDIR:-/tmp}/squagle-linux-check}"
mkdir -p "$work"

# What the XAML compiler would generate from App.xaml and MainWindow.xaml.
cat > "$work/XamlStubs.cs" <<'CS'
namespace Squagle;
public partial class App { private void InitializeComponent() { } }
public sealed partial class MainWindow
{
    private readonly Microsoft.UI.Xaml.Controls.Grid Root = null!;
    private void InitializeComponent() { }
}
CS

# The real project file, with sources pointed at the repo and the XAML pages left out.
sed -e "s|Include=\"\\.\\.\\\\Squagle.Core|Include=\"$repo/src/Squagle.Core|" \
    -e "s|Include=\"Assets|Include=\"$repo/src/Squagle/Assets|g" \
    -e "/<AppxManifest /d; /Include=\"Models/d; s|<GenerateAppxPackageOnBuild>.*||" \
    -e "s|<ApplicationManifest>.*||; s|<ApplicationIcon>.*||" \
    -e "s|</Project>|  <PropertyGroup><EnableWindowsTargeting>true</EnableWindowsTargeting><EnableDefaultItems>false</EnableDefaultItems><WindowsAppSDKSelfContained>false</WindowsAppSDKSelfContained><SelfContained>false</SelfContained><AppxGeneratePriEnabled>false</AppxGeneratePriEnabled><EnableMsixTooling>false</EnableMsixTooling></PropertyGroup><ItemGroup><Compile Include=\"$repo/src/Squagle/**/*.cs\" Exclude=\"$repo/src/Squagle/bin/**;$repo/src/Squagle/obj/**\" /><Compile Include=\"XamlStubs.cs\" /></ItemGroup></Project>|" \
    "$repo/src/Squagle/Squagle.csproj" > "$work/Squagle.csproj"

dotnet build "$work/Squagle.csproj" -v q -nologo -clp:NoSummary "$@"
echo "Linux compile check passed"
