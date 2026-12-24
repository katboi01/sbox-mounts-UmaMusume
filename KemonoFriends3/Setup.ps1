<#
.SYNOPSIS
Links the files of Kemono Friends 3 to this mount's folder, as mounts can't read any other folder. Setup.bat starts this.

.PARAMETER Assets
The game's folder named "assets", if it isn't in its usual place.

.PARAMETER Remove
Removes the links. The game's files stay.
#>
param(
	[string] $Assets,
	[switch] $Remove
)

$ErrorActionPreference = "Stop"
$mount = $PSScriptRoot

function Get-Entry( [string] $name ) {
	# Links to folders that are gone also have to be found.
	Get-ChildItem -LiteralPath $mount -Force | Where-Object { $_.Name -eq $name }
}

# Returns whether the name is free now. Only ever deletes a link, never what is in the folder it leads to.
function Remove-Link( [string] $name ) {
	$entry = Get-Entry $name
	if ( -not $entry ) { return $true }
	if ( -not $entry.LinkType ) { return $false }
	[IO.Directory]::Delete( $entry.FullName, $false )
	return $true
}

function Add-Link( [string] $name, [string] $target ) {
	if ( -not (Remove-Link $name) ) {
		Write-Host "$name is a folder with files instead of a link, so it stays as it is." -ForegroundColor Yellow
		return
	}
	New-Item -ItemType Junction -Path (Join-Path $mount $name) -Target $target | Out-Null
	Write-Host "$name -> $target" -ForegroundColor Green
}

function Test-Assets( [string] $folder ) {
	[bool] (Get-ChildItem -LiteralPath $folder -Filter "ch_*.prefab" -File | Select-Object -First 1)
}

try {
	if ( $Remove ) {
		foreach ( $name in "GameAssets", "GameCache" ) {
			if ( Remove-Link $name ) { Write-Host "$name is removed." -ForegroundColor Green }
			else { Write-Host "$name is a folder with files instead of a link, so it stays." -ForegroundColor Yellow }
		}
		Write-Host "The game's files are untouched. You can delete this folder now."
		exit 0
	}

	# The mount looks for the links in this place.
	$parent = Split-Path $mount -Parent
	if ( (Split-Path $mount -Leaf) -ne "KemonoFriends3" -or (Split-Path $parent -Leaf) -ne "mounts" -or -not (Test-Path -LiteralPath "$mount\package.local.kemonofriends3.dll") ) {
		throw "This has to be in sbox\mounts\KemonoFriends3. Extract all of KemonoFriends3.zip into the mounts folder of s&box and run it there."
	}

	# The game's own folder has a Japanese name, so it's found by what is in it.
	if ( $Assets ) {
		if ( -not (Test-Path -LiteralPath $Assets -PathType Container) ) { throw "There is no folder $Assets." }
		$Assets = (Resolve-Path -LiteralPath $Assets).ProviderPath
		if ( -not (Test-Assets $Assets) ) { throw "$Assets has no characters (ch_*.prefab)." }
	}
	else {
		$Assets = Get-Item "$env:USERPROFILE\AppData\LocalLow\Appirits\*\StreamingAssets\assets" -ErrorAction SilentlyContinue |
			Where-Object { Test-Assets $_.FullName } | Select-Object -First 1 -ExpandProperty FullName
		if ( -not $Assets ) { throw "Couldn't find the game's files. Start Kemono Friends 3, let it download its data, then run this again." }
	}
	Add-Link "GameAssets" $Assets

	$cache = [IO.Path]::GetTempPath(), "$env:LOCALAPPDATA\Temp" | ForEach-Object { Get-Item (Join-Path $_ "Appirits\*\CHARA_DATA.d") -ErrorAction SilentlyContinue } |
		Select-Object -First 1 -ExpandProperty DirectoryName
	if ( $cache ) { Add-Link "GameCache" $cache }
	else { Write-Host "Couldn't find the list of names, so some Friends go by their numbers. For their names, start the game once and run this again." -ForegroundColor Yellow }

	Write-Host "Done. Restart s&box if it's open, then enable the Kemono Friends 3 mount."
	exit 0
}
catch {
	Write-Host $_.Exception.Message -ForegroundColor Red
	exit 1
}
