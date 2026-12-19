# Own only the unique scratch directory created by this invocation.
function New-RescueScratch {
    $path = Join-Path ([IO.Path]::GetTempPath()) ('RescueTest-'+[guid]::NewGuid().ToString('N'))
    (New-Item -ItemType Directory -Path $path -ErrorAction Stop).FullName
}
function Remove-RescueScratch([string]$Path) {
    try {
        $root = [IO.DirectoryInfo]::new([IO.Path]::GetTempPath()).FullName.TrimEnd('\')
        $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
        if (!$item.PSIsContainer -or $item.Parent.FullName -ne $root -or
            $item.Name -notmatch '^RescueTest-[a-f0-9]{32}$' -or
            (Resolve-Path -LiteralPath $Path).Path -ne $Path) { throw 'Unexpected scratch path' }
        for ($a=$item; $a; $a=$a.Parent) {
            if ($a.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked path' }
        }
        $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
        $pending.Push($item)
        while ($pending.Count) {
            foreach ($child in $pending.Pop().EnumerateFileSystemInfos()) {
                if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked entry' }
                if ($child -is [IO.DirectoryInfo]) { $pending.Push($child) }
            }
        }
        [IO.Directory]::Delete($item.FullName,$true)
    } catch {
        Write-Warning "Test cleanup incomplete: $Path ($_)"
    }
}
