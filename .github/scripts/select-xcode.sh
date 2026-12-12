#!/usr/bin/env bash
# Select the Xcode that the installed .NET iOS workload requires (#339).
#
# The .NET iOS SDK refuses to build unless the active Xcode matches its own version by exact
# major.minor ("This version of .NET for iOS (27.1.x) requires Xcode 27.1"). The workload floats
# with `dotnet workload install`, and a runner image's DEFAULT Xcode moves on its own schedule, so
# the two drift apart — that is what broke the iOS build on main. Rather than pin either side, read
# the requirement from the SDK pack that was just installed and select the matching Xcode from the
# ones the runner already has.
#
# Environment:
#   DOTNET_ROOT             the .NET install root (set by actions/setup-dotnet); its packs/ holds
#                           the iOS SDK packs. Falls back to the directory of `dotnet`.
#   TARGET_FRAMEWORK        the app's .NET version, e.g. net10.0 (default). Only packs for it count:
#                           the workload also installs older-TFM packs with other requirements.
#   XCODE_APPLICATIONS_DIR  where Xcode_<version>.app lives (default /Applications).
#   XCODE_SELECT_CMD        the command that receives the chosen Developer dir
#                           (default: sudo xcode-select -s). A seam for the tests.
set -euo pipefail

TARGET_FRAMEWORK="${TARGET_FRAMEWORK:-net10.0}"
APPS="${XCODE_APPLICATIONS_DIR:-/Applications}"
XCODE_SELECT_CMD="${XCODE_SELECT_CMD:-sudo xcode-select -s}"
DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(command -v dotnet)")}"

installed_xcodes() { find "$APPS" -maxdepth 1 -name 'Xcode_*.app' 2>/dev/null | sort -V | tr '\n' ' '; }

# The newest pack for this TFM is the one an unversioned net10.0-ios target framework resolves to.
props="$(find "$DOTNET_ROOT/packs" -maxdepth 4 \
           -path "*/Microsoft.iOS.Sdk.${TARGET_FRAMEWORK}_*/targets/Microsoft.iOS.Sdk.Versions.props" 2>/dev/null \
         | sort -V | tail -1)"
if [ -z "$props" ]; then
  echo "::error title=No iOS SDK pack::Found no Microsoft.iOS.Sdk.${TARGET_FRAMEWORK}_* iOS SDK pack under $DOTNET_ROOT/packs — install the maui-ios workload before selecting Xcode." >&2
  exit 1
fi

required="$(sed -n 's:.*<RecommendedXcodeVersion>\([0-9][0-9.]*\)</RecommendedXcodeVersion>.*:\1:p' "$props" | head -1)"
if [ -z "$required" ]; then
  echo "::error title=Xcode requirement not found::$props does not declare a RecommendedXcodeVersion." >&2
  exit 1
fi
major="${required%%.*}"; rest="${required#*.}"; minor="${rest%%.*}"

# Runner images name an install after its full version: Xcode_27.2.app, Xcode_26.4.1.app, and for a
# x.0 release just Xcode_27.app. Accept any of those for the required major.minor.
chosen=""
for candidate in "$APPS/Xcode_${major}.${minor}.app" "$APPS/Xcode_${major}.${minor}".*.app; do
  [ -d "$candidate/Contents/Developer" ] && { chosen="$candidate"; break; }
done
if [ -z "$chosen" ] && [ "$minor" = "0" ] && [ -d "$APPS/Xcode_${major}.app/Contents/Developer" ]; then
  chosen="$APPS/Xcode_${major}.app"
fi

if [ -z "$chosen" ]; then
  echo "::error title=Required Xcode not installed::The installed .NET iOS SDK ($(basename "$(dirname "$(dirname "$props")")")) requires Xcode ${major}.${minor}, which this runner does not have. Installed: $(installed_xcodes). Use a runner image that ships Xcode ${major}.${minor}, or pin the iOS workload to a version matching an installed Xcode." >&2
  exit 1
fi

echo "The .NET iOS SDK $(basename "$(dirname "$(dirname "$props")")") requires Xcode ${major}.${minor}; selecting $chosen."
# Deliberately unquoted: the command is "sudo xcode-select -s" plus the directory as its argument.
$XCODE_SELECT_CMD "$chosen/Contents/Developer"
