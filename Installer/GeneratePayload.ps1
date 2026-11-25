param(
	[Parameter(Mandatory)][string]$PublishDirectory,
	[Parameter(Mandatory)][string]$OutputFile
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $PublishDirectory).Path.TrimEnd('\')
$document = [System.Xml.XmlDocument]::new()
$namespace = 'http://wixtoolset.org/schemas/v4/wxs'

function Add-Element($Parent, [string]$Name, [hashtable]$Attributes) {
	$element = $document.CreateElement($Name, $namespace)
	foreach ($attribute in $Attributes.GetEnumerator()) {
		$element.SetAttribute($attribute.Key, [string]$attribute.Value)
	}
	[void]$Parent.AppendChild($element)
	return $element
}

function Get-StableId([string]$Prefix, [string]$RelativePath) {
	$bytes = [System.Text.Encoding]::UTF8.GetBytes($RelativePath.ToLowerInvariant())
	$hash = [System.Security.Cryptography.SHA256]::Create()
	try {
		return $Prefix + ([BitConverter]::ToString($hash.ComputeHash($bytes))).Replace('-', '')
	}
	finally {
		$hash.Dispose()
	}
}

$wix = Add-Element $document 'Wix' @{}
$fragment = Add-Element $wix 'Fragment' @{}
$group = Add-Element $fragment 'ComponentGroup' @{ Id = 'PayloadFiles' }
$directoryIds = @{ '' = 'INSTALLFOLDER' }

foreach ($directory in Get-ChildItem -LiteralPath $root -Directory -Recurse | Sort-Object FullName) {
	$relative = $directory.FullName.Substring($root.Length + 1)
	$parent = [System.IO.Path]::GetDirectoryName($relative)
	$id = Get-StableId 'dir' $relative
	$parentRef = Add-Element $fragment 'DirectoryRef' @{ Id = $directoryIds[$parent] }
	[void](Add-Element $parentRef 'Directory' @{ Id = $id; Name = $directory.Name })
	$directoryIds[$relative] = $id
}

foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse | Sort-Object FullName) {
	$relative = $file.FullName.Substring($root.Length + 1)
	if ($relative -eq 'RSSer.exe' -or $file.Extension -eq '.pdb') { continue }
	$directoryId = $directoryIds[[System.IO.Path]::GetDirectoryName($relative)]
	$id = Get-StableId 'cmp' $relative
	$guid = [Guid]::ParseExact($id.Substring(3, 32), 'N').ToString()
	$component = Add-Element $group 'Component' @{ Id = $id; Directory = $directoryId; Guid = $guid }
	[void](Add-Element $component 'File' @{ Source = $file.FullName })
	[void](Add-Element $component 'RegistryValue' @{
		Root = 'HKCU'; Key = 'Software\RSSer\Installer'; Name = $id
		Type = 'integer'; Value = '1'; KeyPath = 'yes'
	})
}

foreach ($relative in $directoryIds.Keys | Where-Object { $_ -ne '' }) {
	$id = Get-StableId 'cleanup' $relative
	$component = Add-Element $group 'Component' @{ Id = $id; Directory = $directoryIds[$relative]; Guid = '*' }
	[void](Add-Element $component 'RemoveFolder' @{ Id = $id; On = 'uninstall' })
	[void](Add-Element $component 'RegistryValue' @{
		Root = 'HKCU'; Key = 'Software\RSSer\Installer'; Name = $id
		Type = 'integer'; Value = '1'; KeyPath = 'yes'
	})
}
$document.Save($OutputFile)
