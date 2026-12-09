#!/bin/sh
# Pure tests (no game, no Steam): compiles the model files with the tests and runs them under mono.
set -e
cd "$(dirname "$0")/.."
mkdir -p build/tests
mcs -nologo -out:build/tests/HandshakeTests.exe RavenM/DevSession/HandshakeModel.cs RavenM/DevSession/DevLobbyModel.cs tests/HandshakeTests.cs
mono build/tests/HandshakeTests.exe
