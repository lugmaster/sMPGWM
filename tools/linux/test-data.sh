#!/bin/sh
set -eu

work=$(mktemp -d)
cd /src
tar --exclude=.godot --exclude=bin --exclude=obj --exclude=TestResults \
    -cf "$work/source.tar" sMPGWM.Game sMPGWM.Tests
cd "$work"
tar -xf source.tar
dotnet test sMPGWM.Tests/sMPGWM.Tests.csproj -m:1 -p:UseSharedCompilation=false \
    --filter 'FullyQualifiedName~FileLoader.JsonParserTests|FullyQualifiedName~FileLoader.YamlParserTests|FullyQualifiedName~FileLoader.DefinitionDeserializerTests|FullyQualifiedName~FileLoader.UnifiedCatalogueTests|FullyQualifiedName~FileLoader.BoundedYamlTests'
