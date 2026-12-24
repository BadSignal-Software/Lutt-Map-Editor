param([switch]$Portable)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    if(Test-Path 'Map Loader/Cargo.toml'){
        cargo build --locked --release --workspace
        if ($LASTEXITCODE) { throw 'Loader build failed' }
        $win='dist/Loader/Binaries/Win64'
        New-Item -ItemType Directory -Path "$win/ue4ss/Mods" -Force | Out-Null
        Copy-Item 'target/release/lutt_loader.dll','target/release/lutt-bridge.exe' -Destination $win -Force
        Copy-Item 'Map Loader/Mods/LuttMaps' -Destination "$win/ue4ss/Mods" -Recurse -Force
    }
    if(Test-Path 'Level Editor/LuttStudio.csproj'){
        $publish=@('publish','Level Editor/LuttStudio.csproj','-c','Release','-r','win-x64','-o','dist/Editor','--self-contained','false')
        if($Portable){
            $publish[7]='dist/Portable'
            $publish[9]='true'
            $publish+=@('-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true')
        }
        dotnet @publish
        if ($LASTEXITCODE) { throw 'Editor build failed' }
    }
} finally {
    Pop-Location
}
