param(
    [Parameter(Mandatory=$true)][string]$Version,
    [string]$Ref='HEAD',
    [string]$Dotnet='dotnet',
    [string]$Destination='../TainanParking-Releases'
)
$ErrorActionPreference='Stop'
if ($Version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Expected major.minor.patch' }
$sha=git rev-parse --verify "$Ref^{commit}"
if ($LASTEXITCODE -ne 0) { throw 'Invalid commit' }
$tag="v$Version"
$existing=git tag --list $tag
if ($existing -and (git rev-parse "$tag^{commit}") -ne $sha) { throw "$tag already identifies another commit" }
$out=Join-Path $Destination $tag
if (Test-Path -LiteralPath $out) { throw "Refusing to overwrite $out" }
$stage=Join-Path ([IO.Path]::GetTempPath()) ("parking-release-"+[guid]::NewGuid().ToString('N'))
$src=Join-Path $stage 'source'
$files=Join-Path $stage 'assets'
New-Item -ItemType Directory -Path $files | Out-Null
$bundle=Join-Path $files "TainanParking-$tag-Source.zip"
git archive -o $bundle --format=zip $sha
if ($LASTEXITCODE -ne 0) {throw 'Archive failed'}
Expand-Archive -LiteralPath $bundle -DestinationPath $src
$project=Join-Path $src 'Parking.csproj'
$declared=([xml](Get-Content -LiteralPath $project -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ }
if ($declared -and $declared -ne $Version) {throw "Project version is $declared"}
$publish=Join-Path $stage 'publish'
& $Dotnet publish $project -c Release -r win-x64 --self-contained true "-p:Version=$Version" "-p:SourceRevisionId=$sha" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o $publish
if ($LASTEXITCODE -ne 0) {throw 'Publish failed'}
$exe=Join-Path $publish 'TainanParking.exe'
if ((Get-Item $exe).VersionInfo.FileVersion -ne "$Version.0") {throw 'File version mismatch'}
Copy-Item -LiteralPath $exe -Destination (Join-Path $files "TainanParking-$tag-win-x64.exe")
Copy-Item -LiteralPath (Join-Path $src 'TainanParking.pdf') -Destination (Join-Path $files "TainanParking-$tag.pdf")
$hashes=Get-ChildItem -LiteralPath $files -File | Sort-Object Name | ForEach-Object {
    (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash.ToLowerInvariant()+'  '+$_.Name
}
Set-Content -LiteralPath (Join-Path $files 'SHA256SUMS.txt') -Value $hashes -Encoding ASCII
New-Item -ItemType Directory -Path $out | Out-Null
Get-ChildItem -LiteralPath $files -File | Copy-Item -Destination $out
Write-Output "$tag $sha $out"
