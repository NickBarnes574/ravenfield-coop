#!/bin/sh
# Build RavenM.dll on Linux without Visual Studio or the dotnet SDK.
# Needs: mono (apt install mono-devel), curl, unzip.
# Usage: ./build.sh [BepInEx core dir]
#   Reference DLLs (game libs, Unity modules, Roslyn compiler) are downloaded from nuget.org into tools/.
#   BepInEx core dir must hold BepInEx.dll and 0Harmony.dll (default: the game's BepInEx/core via $RAVENFIELD).
set -e
cd "$(dirname "$0")"
ROOT="$(pwd)"
BEP="${1:-${RAVENFIELD:-$HOME/.steam/debian-installation/steamapps/common/Ravenfield}/BepInEx/core}"
TOOLS="$ROOT/tools"
OUT="$ROOT/build"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' RavenM/RavenM.csproj)"
mkdir -p "$TOOLS" "$OUT"

fetch() { # id version
    d="$TOOLS/$1.$2"
    [ -d "$d" ] && return
    curl -fsSL -o "$d.nupkg" "https://api.nuget.org/v3-flatcontainer/$1/$2/$1.$2.nupkg"
    unzip -qo "$d.nupkg" -d "$d" && rm "$d.nupkg"
}
fetch ravenfield.gamelibs 0.40.1
fetch ravenfield.thirdpartylibs 0.32.1
fetch unityengine.modules 2021.3.33   # 2020.3.48 is only on nuget.bepinex.dev; module API is the same for our use
fetch microsoft.net.compilers 4.2.0   # Roslyn csc.exe, runs under mono

# GAME_MANAGED=<game>/ravenfield_Data/Managed builds against the player's actual game build (recommended:
# the nuget game libs are EA40 and may differ). Only the three game assemblies are swapped in.
if [ -n "$GAME_MANAGED" ]; then
    for f in Assembly-CSharp.dll; do cp -f "$GAME_MANAGED/$f" "$TOOLS/ravenfield.gamelibs.0.40.1/lib/$f"; done
    for f in Assembly-CSharp-firstpass.dll com.rlabrecque.steamworks.net.dll; do cp -f "$GAME_MANAGED/$f" "$TOOLS/ravenfield.thirdpartylibs.0.32.1/lib/$f"; done
    chmod u+w "$TOOLS"/ravenfield.*/lib/*.dll
fi

[ -f "$BEP/BepInEx.dll" ] || { echo "BepInEx core not found at $BEP (pass it as the first argument)"; exit 1; }

cat > "$OUT/MyPluginInfo.cs" <<EOF
namespace RavenM { internal static class MyPluginInfo {
    public const string PLUGIN_GUID = "RavenM"; public const string PLUGIN_NAME = "RavenM"; public const string PLUGIN_VERSION = "$VERSION"; } }
EOF

M=/usr/lib/mono/4.5; NS="$M/Facades/netstandard.dll"
# With GAME_MANAGED, compile against the game's own (Unity) class libraries too: system mono's 4.5 mscorlib
# places some types (e.g. Stack<T>) differently, which made LobbySystem fail to load in game (9 Dec).
if [ -n "$GAME_MANAGED" ]; then M="$GAME_MANAGED"; NS="$M/netstandard.dll"; fi
REFS="-r:$M/mscorlib.dll -r:$M/System.dll -r:$M/System.Core.dll -r:$NS \
      -r:$M/System.IO.Compression.dll -r:$M/System.Net.Http.dll -r:$M/System.Xml.dll \
      -r:$BEP/BepInEx.dll -r:$BEP/0Harmony.dll"
for f in $(find "$TOOLS"/ravenfield.* "$TOOLS"/unityengine.* -name '*.dll' ! -name netstandard.dll); do REFS="$REFS -r:$f"; done

cd RavenM
RES=""
for r in marker.png marker_left.png marker_right.png mic.png kickanimcontroller UIBundle; do
    RES="$RES -resource:assets/$r,RavenM.assets.$r"
done
mono "$TOOLS/microsoft.net.compilers.4.2.0/tools/csc.exe" -noconfig -nologo -langversion:latest -unsafe -optimize \
    -target:library -nostdlib -nowarn:CS0618,CS0414,CS0169,CS0649 -out:"$OUT/RavenM.dll" \
    $REFS $RES $(find . -name '*.cs') "$OUT/MyPluginInfo.cs"
echo "Built $OUT/RavenM.dll (v$VERSION). Install: copy it to <game>/BepInEx/plugins/"
