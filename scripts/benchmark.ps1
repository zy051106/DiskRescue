# PowerShell 7. Only generated fixtures under unique local benchmark folders are removed.
param([ValidateSet('Quick','Small','SmallSample','Medium','Mixed','1GiB','5GiB','10GiB')]$Case='Quick',
      [string]$From=[IO.Path]::GetTempPath(),[string]$To=[IO.Path]::GetTempPath(),
      [ValidateRange(3,9)][int]$Rounds=3,[switch]$Explorer,[switch]$Verify,[switch]$Baseline,
      [ValidateRange(1,128)][int]$RoboThreads,[switch]$CompareFour,[switch]$Preview,
      [ValidateSet('130','131','132','133','134')]$BaselineVersion='134',[switch]$Audit,[switch]$SelectFiles,
      [ValidateSet('DiskRescue','Previous','Robocopy')]$FirstOnly)
$ErrorActionPreference='Stop'
if($SelectFiles -and $Explorer){throw 'Manual Explorer timing only supports folder mode'}
$exe=(Resolve-Path "$PSScriptRoot\..\build\DiskRescue.exe").Path
if($Preview){$exe=(Resolve-Path "$PSScriptRoot\..\build\preview\DiskRescue.exe").Path}
$token='DiskRescueBench-'+[guid]::NewGuid().ToString('N')
foreach($base in @($From,$To)){
    if($base -notmatch '^[A-Za-z]:\\' -or !(Test-Path -LiteralPath $base -PathType Container)){throw 'Existing local folders only'}
    $drive=[IO.DriveInfo]::new([IO.Path]::GetPathRoot($base))
    if ($drive.DriveType -notin 'Fixed','Removable'){throw 'Local disks only'}
    if($drive.AvailableFreeSpace -lt 4GB){throw 'Insufficient space'}
}
$src=(New-Item -ItemType Directory -Path (Join-Path $From "$token-src")).FullName
$dst=(New-Item -ItemType Directory -Path (Join-Path $To "$token-dst")).FullName
function ClearFixture($dir){
    $real=(Resolve-Path -LiteralPath $dir).Path
    if($real -notin @($src,$dst) -or !(Split-Path $real -Leaf).StartsWith($token)){throw 'Unexpected benchmark folder'}
    foreach($file in Get-ChildItem -LiteralPath $real -Force -Recurse){
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link'}
        if(!$file.PSIsContainer -and $file.Name -notmatch '^fixture-\d+\.bin$'){throw 'Unexpected file'}
    }
    Remove-Item -LiteralPath $real -Recurse -Force
}
$spec=switch($Case){
    Quick { @(256KB)*160 + @(64MB) }
    Small { 0..9999 | ForEach-Object { (1+($_%64))*4096 } }
    SmallSample { 0..1279 | ForEach-Object { (1+($_%64))*4096 } }
    Medium { @(4MB)*128 }
    Mixed { @(16KB)*500+@(8MB)*32+@(256MB) }
    '1GiB' {1GB}
    '5GiB' {5GB}
    '10GiB' {10GB}
}
$total=($spec|Measure-Object -Sum).Sum
foreach($d in @($src,$dst)){
    if([IO.DriveInfo]::new([IO.Path]::GetPathRoot($d)).AvailableFreeSpace -lt 2*$total+2GB){throw 'Insufficient space for generated data'}
}
$rng=[Random]::new(134)
$buffer=[byte[]]::new(4MB)
$rng.NextBytes($buffer)
$i=0
foreach($size in $spec){
    $p=Join-Path $src "fixture-$i.bin"
    [BitConverter]::GetBytes([int]$i).CopyTo($buffer,0)
    $stream=[IO.File]::Open($p,'CreateNew','Write')
    try{
        for($left=$size;$left -gt 0;$left-=$buffer.Length){$stream.Write($buffer,0,[int][Math]::Min([long]$buffer.Length,[long]$left))}
    }finally{$stream.Dispose()}
    $i++
}
$methods=@('DiskRescue','Robocopy')
$inputs=if($SelectFiles){([IO.DirectoryInfo]::new($src)).GetFiles().FullName}else{$src}
$roboOptions=@()
if($RoboThreads){$roboOptions+="/MT:$RoboThreads"}
if($CompareFour){$methods+='Capped4'}
if($Baseline -or $FirstOnly -eq 'Previous'){
    $previous=(Resolve-Path "$PSScriptRoot\..\build\baseline-$BaselineVersion\DiskRescue.exe").Path
    $methods+='Previous'
}
if($Explorer){$methods+='Explorer'}
if($FirstOnly){$methods=@($FirstOnly)}
$passes=if($FirstOnly){1}else{$Rounds}
$results=for($round=0;$round -lt $passes;$round++){
    for($j=0;$j -lt $methods.Count;$j++){
        $method=$methods[($round+$j)%$methods.Count]
        $toRoot=(New-Item -ItemType Directory -Path (Join-Path $dst "$method-$round")).FullName
        $result=Join-Path $toRoot (Split-Path $src -Leaf)
        if($SelectFiles){$toRoot=(New-Item -ItemType Directory -Path $result).FullName}
        $details=''
        $watch=[Diagnostics.Stopwatch]::StartNew()
        if($method -in 'DiskRescue','Previous','Capped4'){
            $program=if($method -eq 'Previous'){$previous}else{$exe}
            $start=[Diagnostics.ProcessStartInfo]::new($program,'--transfer-worker')
            $start.UseShellExecute=$false
            $start.CreateNoWindow=$true
            $start.EnvironmentVariables['DISKRESCUE_EPHEMERAL']='1'
            $start.RedirectStandardInput=$true
            $start.RedirectStandardOutput=$true
            $start.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
            $worker=[Diagnostics.Process]::Start($start)
            $request=@{Inputs=@($inputs);Target=$toRoot;Verify=[bool]$Verify}
            if($method -eq 'Capped4'){$request.WorkerLimit=4}
            $worker.StandardInput.WriteLine(($request|ConvertTo-Json -Compress))
            $worker.StandardInput.Flush()
            $firstLine=$worker.StandardOutput.ReadLine()
            $startup=$watch.ElapsedMilliseconds
            $data=$firstLine+"`n"+$worker.StandardOutput.ReadToEnd()
            $worker.WaitForExit()
            $final=($data.Trim() -split '\n')[-1]|ConvertFrom-Json
            if($worker.ExitCode -or $final.Phase -ne 'Completed'){throw "Copy failed: $($final.Phase) $($final.Note)"}
            $details="firstStatusMs=$startup scanMs=$($final.ScanMs) copyMs=$($final.CopyMs) publishMs=$($final.PublishMs)"
            if($null -ne $final.NativeTicks){
                $ms=[Diagnostics.Stopwatch]::Frequency/1000
                if($null -ne $final.HandleTicks){
                    $details+=' create/info ms={0:F0}/{1:F0} opens>=10ms={2} peakMs={3:F1}' -f ($final.HandleTicks/$ms),(($final.OpenTicks-$final.HandleTicks)/$ms),$final.SlowOpens,($final.MaxOpenTicks/$ms)
                }
                $details+=' lane-ms(open/copy/finish)={0:F0}/{1:F0}/{2:F0}' -f ($final.OpenTicks/$ms),($final.NativeTicks/$ms),($final.FinishTicks/$ms)
            }
            $worker.Dispose()
        }elseif($method -eq 'Robocopy'){
            & robocopy.exe $src $result /E /R:0 /W:0 /NFL /NDL /NJH /NJS /NP @roboOptions | Out-Null
            if($LASTEXITCODE -ge 8){throw 'Robocopy failed'}
        }else{
            $elapsed=Read-Host "Manually copy $src into $toRoot using Explorer. Enter elapsed seconds after completion, then press Enter"
        }
        $watch.Stop()
        $seconds=if($method -eq 'Explorer'){[double]$elapsed}else{$watch.Elapsed.TotalSeconds}
        $files=([IO.DirectoryInfo]::new($result)).GetFiles()
        if($files.Count -ne $i -or ($files|Measure-Object Length -Sum).Sum -ne $total){throw 'Incorrect output size/count'}
        $chargeHash=$Verify -and $method -notin 'DiskRescue','Previous','Capped4'
        if($Audit -or $chargeHash){
            $hashTimer=[Diagnostics.Stopwatch]::StartNew()
            $sha=[Security.Cryptography.SHA256]::Create()
            try{
                foreach($file in $files){
                    $original=[IO.File]::OpenRead([IO.Path]::Combine($src,$file.Name))
                    try{$sourceHash=[Convert]::ToHexString($sha.ComputeHash($original))}finally{$original.Dispose()}
                    $copy=$file.OpenRead()
                    try{$copyHash=[Convert]::ToHexString($sha.ComputeHash($copy))}finally{$copy.Dispose()}
                    if($sourceHash -ne $copyHash){throw "Mismatch: $($file.Name)"}
                }
            }finally{$sha.Dispose()}
            if($chargeHash){$seconds+=$hashTimer.Elapsed.TotalSeconds}
        }
        [pscustomobject]@{Method=$method;Round=$round+1;Seconds=$seconds;MiBs=[Math]::Round($total/1MB/$seconds,2)}
        $lanes=if($method -eq 'Robocopy'){$RoboThreads}elseif($method -ne 'Explorer'){(($data.Trim() -split '\n')[-1]|ConvertFrom-Json).Workers}
        Write-Host "$Case $method $($round+1) $($seconds.ToString('F3')) s lanes=$lanes $details"
        if((Resolve-Path -LiteralPath $result).Path -ne $result -or !$result.StartsWith($dst+'\')){throw 'Unsafe path'}
        foreach($file in $files){
            if($file.DirectoryName -ne $result -or $file.Name -notmatch '^fixture-\d+\.bin$' -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected output'}
            $file.Delete()
        }
    }
}
$results | Format-Table
foreach($group in ($results|Group-Object Method)){
    $v=@($group.Group.Seconds|Sort-Object)
    $median=($v[[Math]::Floor(($v.Count-1)/2)]+$v[[Math]::Floor($v.Count/2)])/2
    '{0}  {1} median {2:N3} s  {3:N2} MiB/s' -f $Case,$group.Name,$median,($total/1MB/$median)
}
ClearFixture $src
ClearFixture $dst
$global:LASTEXITCODE=0
