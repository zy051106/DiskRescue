# Compare launch to the first refreshed home form, not a cold boot.
param([switch]$Preview,[ValidateRange(3,11)][int]$Rounds=5)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$old=(Resolve-Path "$root\build\baseline-132\DiskRescue.exe").Path
$new=if($Preview){(Resolve-Path "$root\build\preview\DiskRescue.exe").Path}else{(Resolve-Path "$root\build\DiskRescue.exe").Path}
$dir=(New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('RescueTest-'+[guid]::NewGuid().ToString('N')))).FullName
$compiler=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /platform:x64 /optimize+ "/out:$dir\StartupProbe.exe" "$root\tests\StartupProbe.cs"
if($LASTEXITCODE){throw 'Cannot compile launch probe'}
foreach($count in 0,100){
    $jobs=(New-Item -ItemType Directory -Path (Join-Path $dir "jobs$count")).FullName
    for($i=0;$i -lt $count;$i++){
        $id=[guid]::NewGuid().ToString('N')
        $job=@{Id=$id;Inputs=@('C:\Synthetic\Example');Target='C:\Synthetic\Output';State='Completed'}
        [IO.File]::WriteAllText("$jobs\$id.job",($job|ConvertTo-Json -Compress))
    }
    for($i=0;$i -lt $Rounds;$i++){
        foreach($j in 0,1){
            $index=($i+$j)%2
            $app=@($old,$new)[$index]
            $start=[Diagnostics.ProcessStartInfo]::new("$dir\StartupProbe.exe",('"{0}" "{1}"' -f $app,$jobs))
            $start.UseShellExecute=$false
            $start.CreateNoWindow=$true
            $start.RedirectStandardOutput=$true
            $timer=[Diagnostics.Stopwatch]::StartNew()
            $p=[Diagnostics.Process]::Start($start)
            $line=$p.StandardOutput.ReadLine()
            $ms=$timer.ElapsedMilliseconds
            if(!$p.WaitForExit(10000) -or $line -ne 'ready' -or $p.ExitCode){throw 'Probe failed'}
            $p.Dispose()
            "jobs=$count round=$($i+1) $(@('Previous','Candidate')[$index]) $ms ms"
        }
    }
}
