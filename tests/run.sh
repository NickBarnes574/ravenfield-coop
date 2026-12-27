#!/bin/sh
# Pure tests (no game, no Steam): compiles the model files with the tests and runs them under mono.
set -e
cd "$(dirname "$0")/.."
mkdir -p build/tests
mcs -nologo -out:build/tests/HandshakeTests.exe RavenM/DevSession/HandshakeModel.cs RavenM/DevSession/DevLobbyModel.cs RavenM/DevSession/SteamRouteModel.cs tests/HandshakeTests.cs
mono build/tests/HandshakeTests.exe
mcs -nologo -out:build/tests/HitCheckTests.exe RavenM/Combat/HitCheckModel.cs tests/HitCheckTests.cs
mono build/tests/HitCheckTests.exe
mcs -nologo -out:build/tests/ContentCheckTests.exe RavenM/Content/ContentCheckModel.cs tests/ContentCheckTests.cs
mono build/tests/ContentCheckTests.exe
mcs -nologo -out:build/tests/CoopSessionTests.exe RavenM/Coop/CoopSessionModel.cs tests/CoopSessionTests.cs
mono build/tests/CoopSessionTests.exe
mcs -nologo -out:build/tests/InsertGateTests.exe RavenM/Coop/InsertGateModel.cs tests/InsertGateTests.cs
mono build/tests/InsertGateTests.exe
mcs -nologo -out:build/tests/CoopSquadTests.exe RavenM/Coop/CoopSquadModel.cs tests/CoopSquadTests.cs
mono build/tests/CoopSquadTests.exe
mcs -nologo -out:build/tests/CoopRadioTests.exe RavenM/Coop/CoopRadioModel.cs tests/CoopRadioTests.cs
mono build/tests/CoopRadioTests.exe
