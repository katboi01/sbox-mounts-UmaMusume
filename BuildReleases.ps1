<#
.SYNOPSIS
Builds the mounts of the UmaMusume, KemonoFriends3 and Fnaf branches into the Release folder, each as a folder and a zip.

.DESCRIPTION
Builds what is committed on each branch, in temporary worktrees. The checked out branch and its files stay as they are.
A mount in Release is only replaced once its new build is complete.

.PARAMETER Sbox
The s&box folder. Looked up in the Steam libraries if it's left out.

.PARAMETER Branch
The branches to build. All three if it's left out.

.EXAMPLE
.\BuildReleases.ps1

.EXAMPLE
.\BuildReleases.ps1 -Branch Fnaf -Sbox "D:\SteamLibrary\steamapps\common\sbox"
#>
param(
	[string] $Sbox,
	[ValidateSet( "UmaMusume", "KemonoFriends3", "Fnaf" )]
	[string[]] $Branch = @( "UmaMusume", "KemonoFriends3", "Fnaf" )
)

$ErrorActionPreference = "Stop"

# The project folder of each branch, which is also the name of the built mount.
$projects = @{
	UmaMusume = "UmaMusume"
	KemonoFriends3 = "KemonoFriends3"
	Fnaf = "UnrealEngine4"
}

$repo = $PSScriptRoot
$release = Join-Path $repo "Release"
$temp = Join-Path ([IO.Path]::GetTempPath()) "sbox-mounts-$([Guid]::NewGuid().ToString( 'N' ).Substring( 0, 8 ))"

function Find-Sbox {
	$steam = (Get-ItemProperty "HKCU:\Software\Valve\Steam" -ErrorAction SilentlyContinue).SteamPath
	if ( -not $steam ) { return }
	$libraries = @( $steam )
	$list = Join-Path $steam "steamapps\libraryfolders.vdf"
	if ( Test-Path -LiteralPath $list ) {
		$libraries += Select-String -LiteralPath $list -Pattern '"path"\s+"([^"]+)"' -Encoding UTF8 |
			ForEach-Object { $_.Matches[0].Groups[1].Value.Replace( "\\", "\" ) }
	}
	$libraries | ForEach-Object { [IO.Path]::Combine( $_, "steamapps\common\sbox" ) } |
		Where-Object { Test-Path -LiteralPath "$_\bin\managed\ProjectBuild.exe" } | Select-Object -First 1
}

function Get-Commit( [string] $name ) {
	# Branches have the names of folders, so they need their full names. A fresh clone only has those of the remote.
	foreach ( $ref in "refs/heads/$name", "refs/remotes/origin/$name" ) {
		$commit = git -C $repo for-each-ref --format="%(objectname)" $ref
		if ( $commit ) { return $commit }
	}
	throw "There is no branch $name."
}

function Test-Shaders( [string] $assets ) {
	$missing = Get-ChildItem -LiteralPath $assets -Recurse -Filter *.shader |
		Where-Object { $_.Extension -eq ".shader" -and -not (Test-Path -LiteralPath "$($_.FullName)_c") }
	return -not $missing
}

function Build-Mount( [string] $name ) {
	$project = $projects[$name]
	$commit = Get-Commit $name
	Write-Host "`n=== $name ($($commit.Substring( 0, 8 ))) ===" -ForegroundColor Cyan

	$tree = Join-Path $temp $name
	$built = Join-Path $temp "out\$project"
	git -C $repo worktree add --quiet --detach $tree $commit
	if ( $LASTEXITCODE -ne 0 ) { throw "Couldn't check out $name." }

	$source = Join-Path $tree $project
	# The compilers have to be started from the s&box folder.
	Push-Location -LiteralPath $Sbox
	try {
		# The shader compiler crashes at times. It carries on with the shaders that are left.
		for ( $try = 1; $try -le 3; $try++ ) {
			& .\bin\managed\ShaderCompiler.exe -slang -assets $source | Out-Host
			$code = $LASTEXITCODE
			if ( $code -eq 0 -and (Test-Shaders "$source\Assets") ) { break }
			if ( $try -eq 3 ) { throw "The shaders of $name didn't compile (exit code $code)." }
			Write-Warning "The shaders of $name didn't compile (exit code $code), trying again."
		}

		& .\bin\managed\ProjectBuild.exe --project "$source\.sbproj" --out $built | Out-Host
		if ( $LASTEXITCODE -ne 0 ) { throw "The code of $name didn't compile (exit code $LASTEXITCODE)." }
	}
	finally {
		Pop-Location
	}
	if ( -not (Test-Path "$built\package.local.*.dll") ) { throw "The build of $name has no dll." }

	robocopy "$source\Assets" "$built\Assets" *_c /S /NJH /NJS /NFL /NDL /NP | Out-Host
	if ( $LASTEXITCODE -ge 8 ) { throw "Couldn't copy the shaders of $name." }
	# Licenses of what is in the mount have to come along with it.
	if ( Test-Path -LiteralPath "$source\THIRD-PARTY.txt" ) { Copy-Item -LiteralPath "$source\THIRD-PARTY.txt" $built }
	# What players run to set the mount up.
	Copy-Item "$source\*" $built -Include *.bat, *.ps1

	$zip = Join-Path $temp "out\$project.zip"
	Compress-Archive -Path $built -DestinationPath $zip

	$target = Join-Path $release $project
	if ( Test-Path -LiteralPath $target ) { Remove-Item -LiteralPath $target -Recurse -Force }
	Copy-Item -LiteralPath $built $target -Recurse
	Copy-Item -LiteralPath $zip "$target.zip" -Force
}

if ( -not $Sbox ) { $Sbox = Find-Sbox }
if ( -not $Sbox ) { throw "Couldn't find s&box. Pass its folder with -Sbox." }
if ( -not (Test-Path -LiteralPath "$Sbox\bin\managed\ProjectBuild.exe") ) { throw "$Sbox isn't the s&box folder." }
$Sbox = (Resolve-Path -LiteralPath $Sbox).ProviderPath
Write-Host "Building with $Sbox"
if ( git -C $repo status --porcelain ) { Write-Warning "There are uncommitted changes. Only what is committed gets built." }

New-Item -ItemType Directory -Force $release, $temp | Out-Null
$failed = @()
try {
	foreach ( $name in $Branch ) {
		try {
			Build-Mount $name
		}
		catch {
			Write-Host "$name failed: $_" -ForegroundColor Red
			$failed += $name
		}
	}
}
finally {
	foreach ( $name in $Branch ) {
		$tree = Join-Path $temp $name
		if ( Test-Path -LiteralPath $tree ) { git -C $repo worktree remove --force $tree }
	}
	Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
foreach ( $name in $Branch ) {
	if ( $failed -contains $name ) { Write-Host "$name failed" -ForegroundColor Red }
	else { Write-Host "$name -> Release\$($projects[$name]).zip" -ForegroundColor Green }
}
if ( $failed ) { exit 1 }
exit 0
