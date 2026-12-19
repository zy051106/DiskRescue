# PowerShell 7. Only generated fixtures under unique local benchmark folders are removed.
param([ValidateSet('Quick','Small','Small1000','SmallSample','Medium','Mixed','1GiB','5GiB','10GiB')]$Case='Quick',
      [switch]$WarmOverlap,[switch]$AdaptiveOverlap,[switch]$CompareOverlap,[switch]$RangeIntent,[switch]$CompareRust,[ValidateRange(1,32)][int]$RustWorkers=8,
      [ValidateSet('aligned','kernel','grow','allocation','serial','contention','pipeline','handoff','iocp','asyncCompare','lead','leadCompare','deferred','closeCompare','four','fourCompare','widthCompare','phaseCompare')]$RustMode='aligned',
      [switch]$AutoTarget,[switch]$WindowsTarget,[switch]$CompareFlat,[switch]$CompareSelection,[switch]$ComparePublish,[switch]$CompareMixIntent,[switch]$CompareRanges,[ValidateRange(1,8)][int]$AuditWorkers=1,
      [string]$From=[IO.Path]::GetTempPath(),[string]$To=[IO.Path]::GetTempPath(),
      [ValidateRange(3,9)][int]$Rounds=3,[switch]$Explorer,[switch]$Verify,[switch]$Baseline,
      [ValidateRange(1,128)][int]$RoboThreads,[switch]$CompareFour,[switch]$Preview,
      [ValidateSet('130','131','132','133','134','135','pre136','guard136','137','138','139','1310','1311','1312','1313')]$BaselineVersion='135',[switch]$Audit,[switch]$SelectFiles,[switch]$Existing,
      [ValidateRange(2,12)][int]$OpenBudget,[switch]$CompareQueue,[switch]$DirectWrites,[switch]$SubmitThread,[switch]$CompareRelative,
      [ValidateRange(0,30)][int]$FixtureAgeSeconds=0,[switch]$CompareTree,[switch]$CompareCache,[switch]$CompareOrder,[switch]$CompareAccess,[ValidateRange(4,24)][int]$CompareOpeners,
      [switch]$RoboFirst,[switch]$FreshSources,[switch]$CompareReady,[switch]$TreeIntent,[switch]$CompareSpread,[ValidateRange(4,32)][int]$SpreadLanes,[switch]$CompareWrites,[ValidateRange(4,32)][int]$CompareLanes,[ValidateRange(1,16)][int]$WorkerLimit,
      [switch]$UsbFixture,[switch]$BufferedGuard,[switch]$RepeatSource,[switch]$ForceSingle,[switch]$CompareCommit,[switch]$CompareMixed,[switch]$CompareReadAhead,
      [switch]$CompareTarget,[switch]$CompareChunk,[switch]$CopyIntent,[switch]$BufferedChunk,[ValidateSet('DiskRescue','Previous','Robocopy','Guarded','OldGuarded')]$FirstOnly)
$ErrorActionPreference='Stop'
if($WarmOverlap -and (!$CompareOverlap -or $AdaptiveOverlap)){throw 'WarmOverlap requires fixed CompareOverlap'}
if($AdaptiveOverlap -and !$CompareOverlap){throw 'AdaptiveOverlap requires CompareOverlap'}
if($RangeIntent -and !$CompareRanges){throw 'RangeIntent requires CompareRanges'}
if($CompareRust){
    if($RustMode -in 'widthCompare','phaseCompare' -and ($RustWorkers -ne 8 -or $Rounds -ne 4 -or !$Audit)){throw 'Width comparison requires 8 workers, four balanced rotations and audit'}
    if($RustMode -in 'pipeline','handoff','deferred','closeCompare' -and $RustWorkers -lt 2){throw 'Pipeline requires at least two workers'}
    if(!$Preview -or !$FreshSources -or $RoboThreads -ne 8 -or $Case -notin 'Small1000','Small','SmallSample','Mixed'){throw 'Rust requires fresh preview fixtures and RoboThreads 8'}
    foreach($key in $PSBoundParameters.Keys){
        if($key -notin 'CompareRust','RustWorkers','RustMode','Preview','Case','Rounds','FreshSources','RoboThreads','RoboFirst','Audit','AuditWorkers'){throw "Unsupported Rust comparison option: $key"}
    }
    foreach($path in @($From,$To)){
        if($path -notmatch '^C:\\'){throw 'C only'}
        for($dir=[IO.DirectoryInfo]::new($path);$dir;$dir=$dir.Parent){
            if(!$dir.Exists -or ($dir.Attributes -band 1024)){throw 'Unsafe temporary directory'}
        }
    }
    $rustExe=(Resolve-Path "$PSScriptRoot\..\rust-engine\target\release\diskrescue-lab.exe").Path
}
if($CompareSpread -and !$TreeIntent){throw 'CompareSpread requires TreeIntent'}
if($SpreadLanes -and (!$CompareSpread -or $Case -notin 'SmallSample','Small')){throw 'SpreadLanes requires CompareSpread small files'}
if($TreeIntent -and (!$CompareTree -or !$FreshSources -or $CompareLanes -or $ForceSingle)){throw 'TreeIntent requires fresh CompareTree'}
if($AuditWorkers -gt 1 -and (!$Audit -or $Verify)){throw 'Parallel audit requires -Audit without timed -Verify'}
if($CompareSelection -and (!$Preview -or !$SelectFiles -or !$FreshSources -or $Case -notin 'SmallSample','Small' -or $CompareLanes -or $WorkerLimit -or $UsbFixture -or $Verify -or $FirstOnly -or $ForceSingle)){throw 'CompareSelection requires preview fresh small files with direct selection'}
if($WindowsTarget -and ($AutoTarget -or !$Preview -or $Case -notin 'Small','SmallSample' -or !$FreshSources -or $Verify -or $WorkerLimit -or $SelectFiles -or $Existing -or $UsbFixture -or $CompareChunk)){throw 'WindowsTarget requires fresh preview small-file folders'}
if($AutoTarget -and (!$Preview -or $Case -notin 'Small','SmallSample' -or $FirstOnly -ne 'DiskRescue' -or !$FreshSources -or $Verify -or $WorkerLimit -or $SelectFiles -or $Existing -or $UsbFixture)){throw 'AutoTarget requires isolated preview small-file folder run'}
if($CompareTarget){$CompareChunk=$CopyIntent=$BufferedChunk=$true}
if($BufferedChunk -and !$CopyIntent){throw 'BufferedChunk requires CopyIntent'}
if($CopyIntent -and (!$CompareChunk -or $CompareTree)){throw 'CopyIntent requires flat CompareChunk'}
if($CompareChunk -and (!$Preview -or $Case -notin 'Small','SmallSample','Mixed' -or !$FreshSources -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $ForceSingle -or $Existing -or $SelectFiles -or $CompareCache -or $CompareCommit)){throw 'CompareChunk requires fresh preview folders'}
if($CompareOpeners -and (!$Preview -or $Case -notin 'Small','SmallSample','Mixed' -or !$FreshSources -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $ForceSingle -or $Existing -or $SelectFiles -or $CompareTree)){throw 'CompareOpeners requires preview fresh flat folders'}
if($CompareAccess -and (!$Preview -or $Case -notin 'Small','SmallSample','Mixed' -or !$FreshSources -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $ForceSingle)){throw 'CompareAccess requires preview fresh small or mixed files'}
if($CompareOrder -and (!$Preview -or $Case -notin 'Small','SmallSample' -or !$FreshSources -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $SelectFiles -or $Existing)){throw 'CompareOrder requires preview fresh small folders'}
if($CompareCache -and (!$Preview -or $Case -notin 'Small','SmallSample','Mixed' -or !$FreshSources -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $CompareCommit -or $ForceSingle)){throw 'CompareCache requires preview fresh small or mixed files'}
if($CompareTree -and (!$Preview -or $Case -notin 'SmallSample','Small','Mixed' -or $SelectFiles -or $WorkerLimit -or $Verify -or $UsbFixture -or $FirstOnly)){throw 'CompareTree requires preview small or mixed folder fixtures'}
if($FixtureAgeSeconds -and !$FreshSources){throw 'FixtureAgeSeconds requires separate fresh sources for each method'}
if($CompareRelative -and (!$Preview -or $Case -notin 'SmallSample','Small','Mixed' -or $FirstOnly -or $WorkerLimit -or $Verify -or $UsbFixture)){throw 'CompareRelative requires preview small or mixed fixtures'}
if($SubmitThread -and !$CompareQueue){throw 'SubmitThread requires CompareQueue'}
if($DirectWrites -and !$CompareQueue){throw 'DirectWrites requires CompareQueue'}
if($CompareQueue -and (!$Preview -or $Case -notin 'Mixed','1GiB','5GiB','10GiB' -or $Verify -or $FirstOnly -or $WorkerLimit -or $UsbFixture)){throw 'CompareQueue requires a preview large file'}
if($CompareReadAhead -and (!$Preview -or $Case -notin 'Mixed','1GiB','5GiB','10GiB' -or $Verify -or $FirstOnly -or $WorkerLimit -or $UsbFixture)){throw 'CompareReadAhead requires preview fast copy with a large file'}
if($CompareMixed -and (!$Preview -or $Case -ne 'Mixed' -or $SelectFiles -or $Existing -or $Verify -or $WorkerLimit -or $FirstOnly -or $UsbFixture)){throw 'CompareMixed requires preview Mixed new-folder mode'}
# Guard all fixture locations, including ephemeral worker journals, before any I/O.
foreach($location in @($From,$To,[IO.Path]::GetTempPath())){
    if($location -notmatch '^C:\\' -or $location.Substring(2).Contains(':')){
        throw 'Benchmark restricted to C:'
    }
}
foreach($location in @($From,$To,[IO.Path]::GetTempPath())){
    for($node=[IO.DirectoryInfo]::new($location);$node;$node=$node.Parent){
        if(!$node.Exists -or ($node.Attributes -band [IO.FileAttributes]::ReparsePoint)){
            throw 'Benchmark requires existing non-linked C: paths'
        }
    }
}
if($CompareLanes -and (!$Preview -or $FirstOnly -or $Verify -or $CompareWrites -or $WorkerLimit -or $Case -notin 'Small','SmallSample')){throw 'CompareLanes requires a preview small-file fast copy without a worker cap'}
if($FreshSources -and $RepeatSource){throw 'Select fresh or repeated sources, not both'}
if($CompareWrites -and (!$Preview -or $FirstOnly -or $Verify)){throw 'CompareWrites requires a preview fast copy comparison'}
if($ForceSingle -and (!$Preview -or $BufferedGuard -or $Baseline)){throw 'ForceSingle requires the preview worker'}
if($CompareCommit -and (!$Preview -or !$SelectFiles -or $Verify -or $UsbFixture -or $FirstOnly -or $WorkerLimit -or $ForceSingle -or $Baseline)){throw 'CompareCommit requires preview direct selection'}
if($OpenBudget -and (!$UsbFixture -or $FirstOnly -ne 'DiskRescue')){throw 'OpenBudget requires the preview USB fixture'}
if($BufferedGuard -and !$UsbFixture){throw 'BufferedGuard requires UsbFixture'}
if($UsbFixture -and (!$Preview -or $FirstOnly -notin 'DiskRescue','Previous')){throw 'Use a preview worker for USB simulation'}
if($Existing -and $Explorer){throw 'Existing requires automated mode'}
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
function ClearFixture($dir){
    $real=(Resolve-Path -LiteralPath $dir).Path
    if($real -ne $dir -or (Split-Path $real -Leaf) -notin @("$token-src","$token-dst") -or
        ((Get-Item -LiteralPath $real -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected benchmark folder'}
    foreach($file in Get-ChildItem -LiteralPath $real -Force -Recurse){
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link'}
        if(!$file.PSIsContainer -and $file.Name -notmatch '^fixture-\d+\.bin$'){throw 'Unexpected file'}
    }
    Remove-Item -LiteralPath $real -Recurse -Force
}
$src=$dst=$sourceRoot=$null
try {
$sourceRoot=(New-Item -ItemType Directory -Path (Join-Path $From "$token-src")).FullName
$dst=(New-Item -ItemType Directory -Path (Join-Path $To "$token-dst")).FullName
$spec=switch($Case){
    Quick { @(256KB)*160 + @(64MB) }
    Small { 0..9999 | ForEach-Object { (1+($_%64))*4096 } }
    Small1000 { 0..999 | ForEach-Object { (1+($_%64))*4096 } }
    SmallSample { 0..1279 | ForEach-Object { (1+($_%64))*4096 } }
    Medium { @(4MB)*128 }
    Mixed { @(16KB)*500+@(8MB)*32+@(256MB) }
    '1GiB' {1GB}
    '5GiB' {5GB}
    '10GiB' {10GB}
}
$total=($spec|Measure-Object -Sum).Sum
foreach($d in @($sourceRoot,$dst)){
    if([IO.DriveInfo]::new([IO.Path]::GetPathRoot($d)).AvailableFreeSpace -lt 2*$total+2GB){throw 'Insufficient space for generated data'}
}
$rng=[Random]::new(134)
$buffer=[byte[]]::new(4MB)
$rng.NextBytes($buffer)
function WriteFixture([string]$src){
$i=0
if($CompareTree){foreach($k in 0..15){[void][IO.Directory]::CreateDirectory((Join-Path $src "module-$k"))}}
foreach($size in $spec){
    $p=Join-Path $src "fixture-$i.bin"
    if($CompareTree){$p=Join-Path $src "module-$($i%16)\fixture-$i.bin"}
    [BitConverter]::GetBytes([int]$i).CopyTo($buffer,0)
    $stream=[IO.File]::Open($p,'CreateNew','Write')
    try{
        for($left=$size;$left -gt 0;$left-=$buffer.Length){
            # Detect reordering between otherwise identical 4 MiB chunks.
            [BitConverter]::GetBytes([long]($size-$left)).CopyTo($buffer,4)
            $stream.Write($buffer,0,[int][Math]::Min([long]$buffer.Length,[long]$left))
        }
    }finally{$stream.Dispose()}
    $i++
}
return $i
}
$methods=@('DiskRescue','Robocopy')
if($CompareRust){$methods+='Rust'}
if($CompareRust -and $RustMode -eq 'allocation'){$methods+='RustGrow'}
if($CompareRust -and $RustMode -eq 'contention'){$methods+='RustSerial'}
if($CompareRust -and $RustMode -eq 'handoff'){$methods+='RustPipe'}
if($CompareRust -and $RustMode -eq 'asyncCompare'){$methods+='RustIocp'}
if($CompareRust -and $RustMode -eq 'leadCompare'){$methods+='RustLead'}
if($CompareRust -and $RustMode -eq 'closeCompare'){$methods+='RustClose'}
if($CompareRust -and $RustMode -eq 'fourCompare'){$methods+='RustFour'}
if($CompareRust -and $RustMode -eq 'widthCompare'){$methods=@('Robocopy','Rust','RustFour','RustHalf')}
if($CompareRust -and $RustMode -eq 'phaseCompare'){$methods=@('Robocopy','Rust','RustPair','RustHalf')}
if($CompareAccess){$methods+='Narrow'}
if($CompareTarget){$methods+=@('Chunk','Target')}elseif($CompareChunk -and $CompareLanes){$methods+='Chunk'}elseif($CompareChunk){$methods+=@('Single','Chunk')}
if($CompareOpeners){$methods+='Pipeline'}
if($CompareOrder){$methods+=@('Oldest','Newest')}
if($CompareCache){$methods+=@('Single','Sequential')}
if($CompareTree){$methods+='Tree'}
if($CompareRelative){$methods+='Relative'}
if($CompareQueue){$methods+='Queued'}
if($CompareReadAhead){$methods+='Ahead'}
if($CompareMixed){$methods+='Split'}
if($CompareOverlap){
    if(!$Preview -or !$FreshSources -or $Case -ne 'Mixed' -or $methods.Count -ne 2){throw 'Overlap requires fresh preview mixed folders'}
    foreach($key in $PSBoundParameters.Keys){
        if($key -notin 'CompareOverlap','AdaptiveOverlap','WarmOverlap','Preview','Case','FreshSources','Rounds','RoboThreads','RoboFirst','Audit','AuditWorkers'){throw "Unsupported overlap option: $key"}
    }
    $methods+='Alternate'
    if($AdaptiveOverlap){$methods+='Adaptive'}
    if($WarmOverlap){$methods+='Precompiled'}
}
if($CompareReady){
    if(!$Preview -or !$FreshSources -or $Case -notin 'Mixed','SmallSample','Small' -or $Verify -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $CompareFour -or $CompareLanes -or $CompareSelection -or $ForceSingle -or $Baseline -or $methods.Count -ne 2){throw 'Ready comparison requires isolated fresh preview small or mixed copies'}
    $methods+='Alternate'
}
if($CompareRanges){
    if(!$Preview -or $Case -notin 'Mixed','1GiB','5GiB','10GiB' -or !$FreshSources -or $SelectFiles -or $Existing -or $Verify -or $ForceSingle -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $CompareFour -or $Baseline -or $methods.Count -ne 2){throw 'Ranges require preview fresh mixed or large new folders'}
    $methods+='Alternate'
}
if($CompareMixIntent){
    if(!$Preview -or $Case -ne 'Mixed' -or !$FreshSources -or $SelectFiles -or $Existing -or $Verify -or $ForceSingle -or $WorkerLimit -or $UsbFixture -or $FirstOnly -or $methods.Count -ne 2){throw 'Mixed intent requires preview fresh mixed new folders'}
    $methods+='Alternate'
}
if($CompareCommit){$methods+=@('Single','Handle')}
if($CompareWrites){$methods+='Inline'}
if($ComparePublish){
    if(!$Preview -or !$SelectFiles -or !$Existing -or !$FreshSources -or $Case -notin 'SmallSample','Small' -or $CompareSelection -or $CompareLanes -or $Verify -or $ForceSingle -or $UsbFixture -or $WorkerLimit -or $FirstOnly -or $methods.Count -ne 2){throw 'ComparePublish requires fresh preview small direct selection into existing destination'}
    $methods+='Publish'
}
if($CompareLanes -or $CompareSelection){$methods+='Alternate'}
if($CompareFlat){
    if(!$Preview -or $Case -ne 'SmallSample' -or !$FreshSources -or $Existing -or $WindowsTarget -or $SelectFiles -or $FirstOnly -or $WorkerLimit -or $Verify -or $UsbFixture -or $ForceSingle -or $Baseline -or $CompareFour -or $methods.Count -ne 2){throw 'CompareFlat requires fresh preview SmallSample new folders'}
    $methods+='Alternate'
}
if($CompareLanes -and $CompareChunk -and $BufferedChunk -and !$CompareTarget){
    # Compare the automatic scheduler against one explicit bound, not the legacy copy path.
    $methods=$methods.Where({$_ -ne 'Chunk'})
}
if($RoboFirst){[array]::Reverse($methods)}
$roboOptions=@()
if($RoboThreads){$roboOptions+="/MT:$RoboThreads"}
if($CompareFour){$methods+='Capped4'}
if($Baseline -or $FirstOnly -in 'Previous','OldGuarded'){
    $previous=(Resolve-Path "$PSScriptRoot\..\build\baseline-$BaselineVersion\DiskRescue.exe").Path
    $methods+='Previous'
}
if($Explorer){$methods+='Explorer'}
if($FirstOnly){$methods=@($FirstOnly)}
$passes=if($FirstOnly -and !$RepeatSource){1}else{$Rounds}
$results=for($round=0;$round -lt $passes;$round++){
    for($j=0;$j -lt $methods.Count;$j++){
        $method=$methods[($round+$j)%$methods.Count]
        if(!$src -or $FreshSources){
            $src=if($FreshSources){(New-Item -ItemType Directory -Path (Join-Path $sourceRoot "set-$round-$j")).FullName}else{$sourceRoot}
            $i=WriteFixture $src
            # Separate recently closed files from first access to settled data.
            # Same pre-timing delay for every method, never in the transfer engine.
            if($FixtureAgeSeconds){Start-Sleep -Seconds $FixtureAgeSeconds}
            $inputs=if($SelectFiles){([IO.DirectoryInfo]::new($src)).GetFiles().FullName}else{$src}
        }
        # Both unrestricted kernel runs use the same validated Rust-N namespace.
        $outputName=if($method -eq 'RustHalf'){"Rust-$($round+$Rounds)"}elseif($method -eq 'RustPair'){"Rust-$($round+2*$Rounds)"}else{"$method-$round"}
        $toRoot=(New-Item -ItemType Directory -Path (Join-Path $dst $outputName)).FullName
        $result=Join-Path $toRoot (Split-Path $src -Leaf)
        if($Existing -and !$SelectFiles){[void](New-Item -ItemType Directory -Path $result)}
        if($Existing -and $CompareTree){
            foreach($k in 0..15){
                $branch=[IO.Directory]::CreateDirectory((Join-Path $result "module-$k"))
                [IO.File]::WriteAllText((Join-Path $branch.FullName 'fixture-999999.bin'),'preserve')
            }
        }
        if($SelectFiles){$toRoot=(New-Item -ItemType Directory -Path $result).FullName}
        if($Existing -and $SelectFiles){
            $sentinel=Join-Path $result 'fixture-999999.bin'
            [IO.File]::WriteAllText($sentinel,'preserve')
        }
        $details="ageDelay=$FixtureAgeSeconds "
        $confirmSeconds=$null
        $watch=[Diagnostics.Stopwatch]::StartNew()
        if($method -in 'DiskRescue','Previous','Capped4','Guarded','OldGuarded','Inline','Alternate','Adaptive','Precompiled','Single','Handle','Publish','Split','Ahead','Queued','Relative','Tree','Sequential','Oldest','Newest','Narrow','Pipeline','Chunk','Target'){
            $isChunk=$method -in 'Chunk','Target' -or ($CompareChunk -and $method -eq 'Alternate')
            $program=if($method -in 'Previous','OldGuarded'){$previous}else{$exe}
            $start=[Diagnostics.ProcessStartInfo]::new($program,'--transfer-worker')
            $preparing=$WarmOverlap -or ($CompareReady -and $method -eq 'Alternate')
            if($preparing){$start.Arguments='--transfer-ready'}
            $start.UseShellExecute=$false
            $start.CreateNoWindow=$true
            $start.EnvironmentVariables['DISKRESCUE_EPHEMERAL']='1'
            $start.EnvironmentVariables.Remove('DISKRESCUE_SELECTION_INTENT')
            if(($CompareSelection -and $method -eq 'DiskRescue') -or $CompareCommit -or $CompareRelative -or $CompareAccess){
                $start.EnvironmentVariables['DISKRESCUE_SELECTION_INTENT']='0'
            }
            $start.EnvironmentVariables['DISKRESCUE_LOCAL_OPENERS']=if($method -eq 'Pipeline'){$CompareOpeners}else{0}
            $start.EnvironmentVariables['DISKRESCUE_NARROW_GUARD']=[int]($method -eq 'Narrow')
            $start.EnvironmentVariables['DISKRESCUE_NESTED_MERGE']=[int]($CompareTree -and $Existing -and $method -in 'Tree','Alternate')
            $start.EnvironmentVariables.Remove('DISKRESCUE_MERGE_INTENT')
            if($CompareTree -and $Existing){
                if($TreeIntent -and $method -eq 'Tree'){$start.EnvironmentVariables.Remove('DISKRESCUE_NESTED_MERGE')}
                else{$start.EnvironmentVariables['DISKRESCUE_MERGE_INTENT']='0'}
            }
            $start.EnvironmentVariables['DISKRESCUE_SOURCE_ORDER']=if($method -eq 'Oldest'){'1'}elseif($method -eq 'Newest'){'-1'}else{'0'}
            $start.EnvironmentVariables.Remove('DISKRESCUE_TREE')
            $start.EnvironmentVariables['DISKRESCUE_MIX_TREE']=[int]($CompareTree -and $method -eq 'Tree')
            if($TreeIntent -and $method -eq 'Tree'){
                $start.EnvironmentVariables.Remove('DISKRESCUE_TREE_INTENT')
                $start.EnvironmentVariables.Remove('DISKRESCUE_MIX_TREE')
            }
            $start.EnvironmentVariables['DISKRESCUE_TREE_INTENT']=[int]($TreeIntent -and $method -eq 'Tree')
            $start.EnvironmentVariables['DISKRESCUE_SPREAD_FOLDERS']='0'
            if($CompareSpread){
                foreach($flag in 'TREE_INTENT','MIX_TREE','NESTED_MERGE','MERGE_INTENT'){
                    $start.EnvironmentVariables.Remove("DISKRESCUE_$flag")
                }
                if($method -eq 'Tree' -or $SpreadLanes){
                    if($Case -eq 'Mixed'){$start.EnvironmentVariables['DISKRESCUE_SPREAD_FOLDERS']='1'}
                    else{$start.EnvironmentVariables.Remove('DISKRESCUE_SPREAD_FOLDERS')}
                }
            }
            if($CompareTree -and !$TreeIntent -and $method -eq 'DiskRescue'){$start.EnvironmentVariables['DISKRESCUE_TREE']='0'}
            $start.EnvironmentVariables['DISKRESCUE_RELATIVE']=[int]($method -eq 'Relative' -or ($CopyIntent -and $isChunk))
            $start.EnvironmentVariables['DISKRESCUE_QUEUE_WRITES']=[int]($method -eq 'Queued')
            $start.EnvironmentVariables['DISKRESCUE_RANGES']=[int]($CompareRanges -and $method -eq 'Alternate')
            $start.EnvironmentVariables['DISKRESCUE_RANGE_INTENT']=[int]($RangeIntent -and $method -eq 'Alternate')
            $start.EnvironmentVariables['DISKRESCUE_OVERLAP']=[int]($CompareOverlap -and $method -in 'Alternate','Precompiled')
            $start.EnvironmentVariables['DISKRESCUE_PREPARE_CODE']=[int]($method -eq 'Precompiled')
            if($method -eq 'Adaptive'){$start.EnvironmentVariables['DISKRESCUE_OVERLAP']='adaptive'}
            if(($method -eq 'DiskRescue' -or $CompareOverlap -or $CompareRanges -or $CompareReady) -and !$CompareQueue -and !$CompareReadAhead -and !$CompareWrites){
                $start.EnvironmentVariables.Remove('DISKRESCUE_QUEUE_WRITES')
            }
            $start.EnvironmentVariables['DISKRESCUE_SUBMIT_THREAD']=[int]($SubmitThread -and $method -eq 'Queued')
            $start.EnvironmentVariables['DISKRESCUE_DIRECT_WRITES']=[int]($DirectWrites -and $method -eq 'Queued')
            $start.EnvironmentVariables['DISKRESCUE_CHECKPOINT_READ']=[int]($method -eq 'Ahead')
            $start.EnvironmentVariables['DISKRESCUE_MIX_LANES']=[int]($method -eq 'Split')
            $start.EnvironmentVariables['DISKRESCUE_INLINE_WRITE']=[int]($method -eq 'Inline')
            $start.EnvironmentVariables['DISKRESCUE_SSD_LANES']=if($method -eq 'Alternate'){[string]$CompareLanes}else{'0'}
            if($SpreadLanes -and $method -eq 'Tree'){$start.EnvironmentVariables['DISKRESCUE_SSD_LANES']=[string]$SpreadLanes}
            $start.EnvironmentVariables['DISKRESCUE_USB_FIXTURE']=[int]$UsbFixture.IsPresent
            $start.EnvironmentVariables['DISKRESCUE_SINGLE_OPEN']=[int]($ForceSingle -or $isChunk -or $method -in 'Single','Handle','Sequential')
            $start.EnvironmentVariables['DISKRESCUE_CHUNK']=[int]$isChunk
            $autoPair=$CompareLanes -and $CompareChunk -and $BufferedChunk -and !$CompareTarget
            $winPass=($WindowsTarget -and $method -in 'DiskRescue','Alternate') -or ($CompareFlat -and $method -eq 'Alternate')
            $start.EnvironmentVariables.Remove('DISKRESCUE_MIX_INTENT')
            if($CompareMixIntent -and $method -eq 'DiskRescue'){$start.EnvironmentVariables['DISKRESCUE_MIX_INTENT']='0'}
            if($CompareOverlap -or $CompareReady -or $CompareRanges -or $CompareMixIntent -or $winPass -or ($method -eq 'DiskRescue' -and ($autoPair -or (!$CompareChunk -and !$CompareTree -and !$CompareAccess -and !$CompareOpeners -and !$CompareRelative -and !$CompareCache -and !$CompareOrder -and !$CompareLanes)))){
                $start.EnvironmentVariables.Remove('DISKRESCUE_CHUNK')
                $start.EnvironmentVariables.Remove('DISKRESCUE_LOCAL_OPENERS')
            }
            $start.EnvironmentVariables['DISKRESCUE_BUFFERED_CHUNK']=[int]($BufferedChunk -and $isChunk)
            $start.EnvironmentVariables['DISKRESCUE_TARGET_INTENT']=[int]($AutoTarget -or $method -eq 'Target')
            if($CompareFlat -and $method -eq 'Alternate'){$start.EnvironmentVariables.Remove('DISKRESCUE_WINDOWS_TARGET')}
            elseif($winPass){$start.EnvironmentVariables['DISKRESCUE_WINDOWS_TARGET']='1'}
            elseif($AutoTarget -or $autoPair -or $CompareFlat){$start.EnvironmentVariables['DISKRESCUE_WINDOWS_TARGET']='0'}
            else{$start.EnvironmentVariables.Remove('DISKRESCUE_WINDOWS_TARGET')}
            $start.EnvironmentVariables['DISKRESCUE_SEQUENTIAL_GUARD']=[int]($method -eq 'Sequential')
            $start.EnvironmentVariables['DISKRESCUE_HANDLE_COMMIT']=[int]($method -in 'Handle','Publish')
            $start.EnvironmentVariables['DISKRESCUE_OPEN_BUDGET']=[string]$OpenBudget
            $start.EnvironmentVariables['DISKRESCUE_BUFFERED_GUARD']=[int]$BufferedGuard.IsPresent
            $start.RedirectStandardInput=$true
            $start.RedirectStandardOutput=$true
            $start.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
            $worker=[Diagnostics.Process]::Start($start)
            $startedMs=$watch.ElapsedMilliseconds
            if($preparing){
                $signal=$worker.StandardOutput.ReadLineAsync()
                if(!$signal.Wait(15000) -or $signal.Result -ne 'ready'){
                    $worker.StandardInput.Close()
                    $worker.Dispose()
                    throw 'Worker not ready'
                }
                $readyTime=$watch.Elapsed.TotalSeconds
                $readyMs=$watch.ElapsedMilliseconds
            }
            $request=@{Inputs=@($inputs);Target=$toRoot;Verify=[bool]$Verify}
            if($method -in 'Guarded','OldGuarded'){$request.PreferRobo=$true}
            if($method -eq 'Capped4'){$request.WorkerLimit=4}
            if($WorkerLimit -and $method -in 'DiskRescue','Inline','Alternate'){$request.WorkerLimit=$WorkerLimit}
            $worker.StandardInput.WriteLine(($request|ConvertTo-Json -Compress))
            $worker.StandardInput.Flush()
            $sentMs=$watch.ElapsedMilliseconds
            $firstLine=$worker.StandardOutput.ReadLine()
            $startup=$watch.ElapsedMilliseconds
            $data=$firstLine+"`n"+$worker.StandardOutput.ReadToEnd()
            $stdoutEnd=$watch.ElapsedMilliseconds
            $worker.WaitForExit()
            # Match Robocopy's process-return boundary. Parsing diagnostics,
            # checking strategy coverage and formatting details are not copy time.
            $watch.Stop()
            $exitDelay=$watch.ElapsedMilliseconds-$stdoutEnd
            if($preparing){
                $confirmSeconds=$watch.Elapsed.TotalSeconds-$readyTime
                $details+="readyMs=$readyMs confirmToExitMs=$($watch.ElapsedMilliseconds-$readyMs) "
            }
            $final=($data.Trim() -split '\n')[-1]|ConvertFrom-Json
            if($final.WorkerEntered){
                $scale=[Diagnostics.Stopwatch]::Frequency/1000
                $details+='parent-ms(start/sent)={0}/{1} worker-ms(input/parse/engine)={2:F1}/{3:F1}/{4:F1} ' -f $startedMs,$sentMs,(($final.RequestReceived-$final.WorkerEntered)/$scale),(($final.RequestParsed-$final.RequestReceived)/$scale),(($final.EngineCreated-$final.RequestParsed)/$scale)
            }
            if($worker.ExitCode -or $final.Phase -ne 'Completed'){throw "Copy failed: $($final.Phase) $($final.Note)"}
            if($CompareFlat){
                $chunks=if($method -eq 'DiskRescue'){$i}else{0}
                if($final.ChunkCopies -ne $chunks -or $final.IntentCopies -ne ($i-$chunks) -or
                    $final.BatchValidated -ne $i -or $final.FolderCommits -ne 1){throw 'Flat copy strategy mismatch'}
            }
            if($CompareSpread){
                $guardCount=@($spec.Where({$_ -lt 16MB})).Count
                $spreadCount=if($method -eq 'Tree' -or $SpreadLanes){$guardCount}else{0}
                $expectedLanes=if($SpreadLanes -and $method -eq 'Tree'){$SpreadLanes}else{8}
                if($final.Interleaved -ne $spreadCount -or $final.InitialLanes -ne $expectedLanes -or
                   $final.IntentCopies -ne $guardCount -or $final.RelativeOpens -ne $guardCount){throw 'Unexpected folder scheduling or copy path'}
                $details+="spread=$spreadCount "
            }
            if($CompareReady -and $Case -eq 'Mixed' -and ($final.IntentCopies -ne 532 -or $final.BatchValidated -ne 532)){throw 'Ready benchmark strategy mismatch'}
            if($CompareOverlap){
                $streams=[int]($method -in 'Alternate','Adaptive','Precompiled')
                if($WarmOverlap -and $final.PreparedMethods -ne (12*[int]($method -eq 'Precompiled'))){throw 'Warmup coverage mismatch'}
                if($AdaptiveOverlap -and ($final.StreamWindows -ne (16*[int]($method -eq 'Adaptive')) -or $final.Workers -ne 8)){throw 'Stream sampling or lane restoration failed'}
                $peak=[math]::Round(1000*$final.PeakStreamWaitTicks/[Diagnostics.Stopwatch]::Frequency,2)
                $details+="peakWindowMs=$peak backoffs=$($final.StreamBackoffs) recoveries=$($final.StreamRecoveries) "
                if($final.OverlapStreams -ne $streams -or $final.BatchValidated -ne (532+$streams) -or $final.IntentCopies -ne 532 -or $final.FolderCommits -ne 1 -or $final.Good -ne 533 -or $final.InFlight -ne 0){throw 'Mixed overlap strategy mismatch'}
                $details+="overlap=$streams batchMs=$($final.BatchMs) largeMs=$($final.LargeMs) "
            }
            if($CompareRanges){
                $rangeCount=if($method -eq 'Alternate'){$spec[-1]/4MB}else{0}
                if($final.RangeCopies -ne $rangeCount){throw 'Unexpected native range count'}
                if($RangeIntent -and $final.RangeIntentPairs -ne [int]($method -eq 'Alternate')){throw 'Native copy intent fallback'}
                if($Case -eq 'Mixed' -and ($final.IntentCopies -ne 532 -or $final.BatchValidated -ne 532)){throw 'Mixed baseline mismatch'}
                $details+="ranges=$rangeCount batchMs=$($final.BatchMs) largeMs=$($final.LargeMs) "
            }
            if($CompareMixIntent){
                $expected=if($method -eq 'Alternate'){532}else{0}
                if($final.IntentCopies -ne $expected -or $final.RelativeOpens -ne $expected -or $final.BatchValidated -ne 532 -or $final.FolderCommits -ne 1){throw 'Mixed intent coverage mismatch'}
                $details+="batchMs=$($final.BatchMs) largeMs=$($final.LargeMs) intent=$expected "
            }
            if($ComparePublish){
                if($final.InitialLanes -ne 8 -or $final.RelativeOpens -ne $i){throw 'Selection strategy mismatch'}
                if($method -eq 'Publish'){
                    if($final.HandleCommits -ne $i -or $final.ChunkCopies -ne $i){throw "Incomplete handle publication: $($final.HandleCommits) / $i"}
                    $details+="handleCommits=$($final.HandleCommits) "
                }elseif($final.IntentCopies -ne $i){throw 'Selection baseline inactive'}
            }
            if($AutoTarget -and ($final.ChunkTiming.RelativeCreates -ne $i -or $final.ChunkCopies -ne $i)){throw 'Automatic target not exercised'}
            $details+="firstStatusMs=$startup scanMs=$($final.ScanMs) copyMs=$($final.CopyMs) publishMs=$($final.PublishMs)"
            if($winPass -or ($CompareSelection -and $method -eq 'Alternate') -or
               ($SelectFiles -and $Existing -and $CompareLanes -and !$CompareChunk -and !$UsbFixture -and $method -in 'DiskRescue','Alternate') -or
               ($final.IntentCopies -and $method -eq 'DiskRescue')){
                if($CompareLanes -and $method -eq 'Alternate' -and $final.InitialLanes -ne $CompareLanes){throw 'Unexpected Windows target concurrency'}
                $intentExpected=if($Case -eq 'Mixed'){532}else{$i}
                if($final.IntentCopies -ne $intentExpected -or $final.RelativeOpens -ne $intentExpected){throw 'Windows target not exercised'}
                $details+=" intentCopies=$($final.IntentCopies)"
            }
            if($UsbFixture){
                if($final.Backend -ne 'USB Turbo'){throw 'Turbo scheduler inactive'}
                $details+=" simulatedUSB adjustments=$($final.TurboAdjustments) buffered=$BufferedGuard"
                if($null -ne $final.OpenWorkers){$details+=" openers=$($final.OpenWorkers) p95ms=$($final.PreparedP95Ms)"}
                if($null -ne $final.FirstWindowMs){$details+=" first64ms=$($final.FirstWindowMs) changes=$($final.OpenAdjustments)"}
                if($null -ne $final.UsbSmallMs){$details+=" small/medium/largeMs=$($final.UsbSmallMs)/$($final.UsbMediumMs)/$($final.UsbLargeMs)"}
                if($null -ne $final.PreparedOpens){$details+=" prepared=$($final.PreparedOpens) fallback=$($final.OpenFallbacks) writerWaitMs=$([int]($final.ReadyWaitTicks*1000/[Diagnostics.Stopwatch]::Frequency))"}
            }
            if($null -ne $final.IndexedFolders){$details+=" indexed=$($final.IndexedFolders) validated=$($final.BatchValidated) commits=$($final.FolderCommits)"}
            if($method -in 'Guarded','OldGuarded'){
                if($final.Backend -ne 'Robocopy'){throw "Backend fallback: $($final.Note)"}
                $details+=" lockMs=$($final.LockMs) waitMs=$($final.LockWaitMs) roboMs=$($final.RoboMs) prepareMs=$($final.PrepareMs)"
            }
            if($null -ne $final.NativeTicks){
                $details+=" exitWaitMs=$exitDelay initialLanes=$($final.InitialLanes)"
                $autoSample=$method -eq 'DiskRescue' -and $final.ChunkCopies -and $Case -in 'Small','SmallSample'
                if($method -eq 'DiskRescue' -and $final.ChunkCopies){
                    $details+=" autoChunks=$($final.ChunkCopies)"
                }
                if($autoPair -and $method -eq 'DiskRescue'){
                    if($final.ChunkCopies -ne $i -or $final.RelativeOpens -ne $i){throw 'Automatic chunks not exercised'}
                    $isChunk=$true
                }
                if($autoSample){$isChunk=$true}
                if($autoSample -or ($CompareChunk -and ($method -eq 'Single' -or $isChunk))){
                    if($method -eq 'Alternate' -and $final.InitialLanes -ne $CompareLanes){throw 'Chunk worker count mismatch'}
                    $expectedSmall=if($Case -eq 'Mixed'){500}else{$i}
                    if($final.SingleOpenCopies -ne $expectedSmall -or ($isChunk -and $final.ChunkCopies -ne $expectedSmall)){throw "Chunk comparison inactive: $($final.ChunkCopies)"}
                    $details+=" chunks=$($final.ChunkCopies)"
                    if($CopyIntent -and $isChunk -and $final.RelativeOpens -ne $expectedSmall){throw 'Copy intent not exercised'}
                    if($isChunk){
                        $t=$final.ChunkTiming
                        if($method -eq 'Target' -and $t.RelativeCreates -ne $expectedSmall){throw "Target intent inactive: $($t.RelativeCreates)"}
                        $ms=@($t.CreateTicks,$t.DataTicks,$t.FinishTicks,$t.CloseTicks) | ForEach-Object {[int]($_*1000/[Diagnostics.Stopwatch]::Frequency)}
                        $details+=" target-ms(create/data/check/close)=$($ms -join '/')"
                        if($Case -eq 'Small'){
                            if($t.Closed -ne $expectedSmall){throw 'Missing target close samples'}
                            foreach($field in 'CreateByThousand','CloseByThousand'){
                                $groups=$t.$field | ForEach-Object {[int]($_*1000/[Diagnostics.Stopwatch]::Frequency)}
                                $details+=" $field-ms=$($groups -join ',')"
                            }
                        }
                    }
                }
                if($method -eq 'Pipeline'){
                    $expectedSmall=if($Case -eq 'Mixed'){500}else{$i}
                    if($final.PreparedOpens -ne $expectedSmall -or $final.OpenWorkers -ne $CompareOpeners){throw 'Local pipeline not exercised'}
                    $details+=" openers=$($final.OpenWorkers) prepared=$($final.PreparedOpens) p95ms=$($final.PreparedP95Ms)"
                }
                if($method -eq 'Narrow'){
                    $expectedSmall=if($Case -eq 'Mixed'){500}else{$i}
                    if($final.NarrowOpens -ne $expectedSmall){throw 'Narrow access not exercised'}
                    $details+=" narrow=$($final.NarrowOpens)"
                }
                if($method -in 'Oldest','Newest' -and $final.OrderedFiles -ne $i){throw 'Ordering not active'}
                if($CompareCache -and $method -in 'Single','Sequential'){
                    $expectedSmall=if($Case -eq 'Mixed'){500}else{$i}
                    if($final.SingleOpenCopies -ne $expectedSmall -or ($method -eq 'Sequential' -and $final.SequentialOpens -ne $expectedSmall)){throw 'Cache strategy not exercised'}
                }
                if($CompareTree -and $Existing -and $method -in 'Tree','Alternate'){
                    if($TreeIntent){
                        $guarded=@($spec.Where({$_ -lt 16MB})).Count
                        if($final.IntentCopies -ne $guarded -or $final.RelativeOpens -ne $guarded){throw 'Missing guarded merge copies'}
                        $details+=" guardedMerge=$guarded"
                    }
                    if($final.FolderCommits -ne 0 -or $final.IndexedFolders -ne 17){throw 'Incomplete merge indexing'}
                }elseif($CompareTree -and $method -in 'Tree','Alternate'){
                    $stagedExpected=@($spec.Where({$_ -lt 16MB})).Count
                    if($TreeIntent){
                        if($final.RelativeOpens -ne $stagedExpected -or $final.IntentCopies -ne $stagedExpected){throw 'Missing guarded tree copies'}
                        $details+=" guardedTree=$stagedExpected"
                    }
                    if($final.FolderCommits -ne 1 -or $final.BatchValidated -ne $stagedExpected){throw 'Incomplete tree publication'}
                }
                if($method -eq 'Relative'){
                    if(!$final.RelativeOpens){throw 'Relative opens not exercised'}
                    $details+=" relative=$($final.RelativeOpens)"
                }
                if($method -eq 'Queued' -and !$final.QueuedWrites){throw 'Queued writes inactive'}
                if($CompareQueue -or $final.QueuedWrites){$details+=" queued=$($final.QueuedWrites) thread=$($final.WorkerSubmissions)"}
                if($DirectWrites -and $method -eq 'Queued' -and !$final.DirectWrites){throw 'Direct writes inactive'}
                if($method -eq 'Ahead' -and !$final.CheckpointReads){throw 'Read ahead inactive'}
                if($CompareReadAhead){$details+=" prefetch=$($final.CheckpointReads)"}
                $ms=[Diagnostics.Stopwatch]::Frequency/1000
                if($SubmitThread -and $method -eq 'Queued'){
                    if($final.WorkerSubmissions -ne $final.QueuedWrites){throw 'Incomplete threaded submission'}
                    $details+=' workerSubmitMs={0:F1}' -f ($final.WorkerSubmitTicks/$ms)
                }
                if($final.ReadWaitTicks){
                    $details+=' pump-ms(read/submit/wait/checkpoint)={0:F1}/{1:F1}/{2:F1}/{3:F1}' -f ($final.ReadWaitTicks/$ms),($final.WriteStartTicks/$ms),($final.WriteWaitTicks/$ms),($final.CheckpointTicks/$ms)
                }
                if($null -ne $final.GuardCloseTicks){$details+=' close/rename ms={0:F1}/{1:F1}' -f ($final.GuardCloseTicks/$ms),($final.RenameTicks/$ms)}
                if($null -ne $final.SingleOpenCopies){$details+=" singleOpen=$($final.SingleOpenCopies)"}
                if($CompareCommit){$details+=" handleCommits=$($final.HandleCommits)"}
                if($method -eq 'Split' -and $final.MixedLanes -ne 14){throw 'Mixed scheduler not exercised'}
                if($null -ne $final.SingleOpenFallbacks){$details+=" nativeFallback=$($final.SingleOpenFallbacks)"}
                if($null -ne $final.HandleTicks){
                    $details+=' create/info ms={0:F0}/{1:F0} opens>=10ms={2} peakMs={3:F1}' -f ($final.HandleTicks/$ms),(($final.OpenTicks-$final.HandleTicks)/$ms),$final.SlowOpens,($final.MaxOpenTicks/$ms)
                }
                $details+=' lane-ms(open/copy/finish)={0:F0}/{1:F0}/{2:F0}' -f ($final.OpenTicks/$ms),($final.NativeTicks/$ms),($final.FinishTicks/$ms)
            }
            $worker.Dispose()
        }elseif($method -like 'Rust*'){
            $variant=switch($method){
                RustGrow {'grow'}
                RustSerial {'serial'}
                RustPipe {'pipeline'}
                RustIocp {'iocp'}
                RustLead {'lead'}
                RustClose {'deferred'}
                RustFour {'four'}
                default {if($RustMode -in 'allocation','contention','handoff','asyncCompare','leadCompare','closeCompare','fourCompare','widthCompare','phaseCompare'){'kernel'}else{$RustMode.ToLowerInvariant()}}
            }
            $rustLanes=if($method -eq 'RustHalf'){4}elseif($method -eq 'RustPair'){2}else{$RustWorkers}
            $answer=& $rustExe $src $toRoot $rustLanes $variant
            $watch.Stop()
            if($LASTEXITCODE -ne 0 -or $answer -notlike "validated=$i lane-ms*"){throw 'Rust worker failed validation'}
            $details+="mode=$variant $answer"
        }elseif($method -eq 'Robocopy'){
            & robocopy.exe $src $result /E /R:0 /W:0 /NFL /NDL /NJH /NJS /NP @roboOptions | Out-Null
            if($LASTEXITCODE -ge 8){throw 'Robocopy failed'}
        }else{
            $elapsed=Read-Host "Manually copy $src into $toRoot using Explorer. Enter elapsed seconds after completion, then press Enter"
        }
        $watch.Stop()
        $seconds=if($method -eq 'Explorer'){[double]$elapsed}else{$watch.Elapsed.TotalSeconds}
        if($CompareRust -and $RustMode -eq 'phaseCompare' -and $method -like 'Rust*'){
            if($answer -notmatch 'wall-us\(setup/work/check/publish\)=(\d+)/(\d+)/(\d+)/(\d+)$'){throw 'Missing Rust timing phases'}
            $inside=[long]$Matches[1]+[long]$Matches[2]+[long]$Matches[3]+[long]$Matches[4]
            $outside=[math]::Round($seconds*1000-$inside/1000,2)
            if($outside -lt 0){throw 'Rust timing exceeds parent elapsed'}
            $details+=" outsideMs=$outside"
        }
        $files=([IO.DirectoryInfo]::new($result)).GetFiles()
        if($CompareTree){
            $files=@(foreach($k in 0..15){
                $child=Get-Item -LiteralPath (Join-Path $result "module-$k")
                if($child.Attributes -band 1024){throw 'Unexpected link'}
                if($Existing -and [IO.File]::ReadAllText((Join-Path $child.FullName 'fixture-999999.bin')) -cne 'preserve'){throw 'Merge sentinel changed'}
                foreach($file in $child.GetFiles()){
                    if($Existing -and $file.Name -eq 'fixture-999999.bin'){continue}
                    if($file.Name -notmatch '^fixture-(\d+)\.bin$' -or [int]$Matches[1]%16 -ne $k){throw 'Wrong subtree'}
                    $file
                }
            })
        }
        if($Existing -and $SelectFiles){
            if([IO.File]::ReadAllText($sentinel) -cne 'preserve'){throw 'Existing target changed'}
            $files=@($files.Where({$_.FullName -ne $sentinel}))
        }
        if($files.Count -ne $i -or ($files|Measure-Object Length -Sum).Sum -ne $total){throw 'Incorrect output size/count'}
        # Validate each expected fixture outside the timer, even without -Audit.
        # Totals alone cannot catch two compensating truncations/extensions.
        $seen=[bool[]]::new($i)
        foreach($file in $files){
            if($file.Name -cnotmatch '^fixture-(0|[1-9][0-9]*)\.bin\z' -or ($file.Attributes -band 1024)){throw 'Unexpected fixture or link'}
            $number=[int]$Matches[1]
            if($number -ge $i -or $seen[$number] -or $file.Length -ne $spec[$number]){throw "Unexpected file number or length: $($file.Name)"}
            $seen[$number]=$true
        }
        $chargeHash=$Verify -and $method -notin 'DiskRescue','Previous','Capped4'
        if($AuditWorkers -gt 1){
            # Keep untimed audit independent of timed verification. Batch by lane
            # to avoid launching one PowerShell task per file. Fail closed on any missing result.
            $auditPaths=[string[]]$files.FullName
            $checked=@(0..($AuditWorkers-1) | ForEach-Object -ThrottleLimit $AuditWorkers -Parallel {
                $ErrorActionPreference='Stop'
                $paths=$using:auditPaths
                $prefix=$using:result
                $sha=[Security.Cryptography.SHA256]::Create()
                $count=0
                try{
                    for($idx=$_;$idx -lt $paths.Length;$idx+=$using:AuditWorkers){
                        $path=$paths[$idx]
                        $original=[IO.File]::OpenRead([IO.Path]::Combine($using:src,$path.Substring($prefix.Length+1)))
                        try{$a=[Convert]::ToHexString($sha.ComputeHash($original))}finally{$original.Dispose()}
                        $copy=[IO.File]::OpenRead($path)
                        try{$b=[Convert]::ToHexString($sha.ComputeHash($copy))}finally{$copy.Dispose()}
                        if($a -ne $b){throw "Mismatch: $path"}
                        $count++
                    }
                }finally{$sha.Dispose()}
                $count
            })
            if($checked.Count -ne $AuditWorkers -or ($checked|Measure-Object -Sum).Sum -ne $i){throw 'Incomplete parallel audit'}
            $details+=" SHA256=$i"
        }elseif($Audit -or $chargeHash){
            $hashTimer=[Diagnostics.Stopwatch]::StartNew()
            $sha=[Security.Cryptography.SHA256]::Create()
            try{
                foreach($file in $files){
                    $original=[IO.File]::OpenRead([IO.Path]::Combine($src,$file.FullName.Substring($result.Length+1)))
                    try{$sourceHash=[Convert]::ToHexString($sha.ComputeHash($original))}finally{$original.Dispose()}
                    $copy=$file.OpenRead()
                    try{$copyHash=[Convert]::ToHexString($sha.ComputeHash($copy))}finally{$copy.Dispose()}
                    if($sourceHash -ne $copyHash){throw "Mismatch: $($file.Name)"}
                }
            }finally{$sha.Dispose()}
            if($chargeHash){$seconds+=$hashTimer.Elapsed.TotalSeconds}
        }
        [pscustomobject]@{Method=$method;Round=$round+1;Seconds=$seconds;MiBs=[Math]::Round($total/1MB/$seconds,2);ConfirmSeconds=$confirmSeconds}
        $lanes=if($method -eq 'Robocopy'){$RoboThreads}elseif($method -like 'Rust*'){$rustLanes}elseif($method -ne 'Explorer'){(($data.Trim() -split '\n')[-1]|ConvertFrom-Json).Workers}
        Write-Host "$Case $method $($round+1) $($seconds.ToString('F3')) s lanes=$lanes $details"
        if((Resolve-Path -LiteralPath $result).Path -ne $result -or !$result.StartsWith($dst+'\')){throw 'Unsafe path'}
        foreach($file in $files){
            $folder=$file.Directory
            if($CompareTree){
                if($folder.Name -notmatch '^module-\d+$' -or ($folder.Attributes -band 1024)){throw 'Unexpected module'}
                $folder=$folder.Parent
            }
            if($folder.FullName -ne $result -or $file.Name -notmatch '^fixture-\d+\.bin$' -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Unexpected output'}
            $file.Delete()
        }
        if($FreshSources){
            $fresh=Get-Item -LiteralPath $src -Force
            if($fresh.Parent.FullName -ne $sourceRoot -or $fresh.Name -ne "set-$round-$j" -or ($fresh.Attributes -band 1024)){throw 'Unexpected fixture path'}
            if($CompareTree){
                foreach($module in $fresh.GetDirectories()){
                    if($module.Name -notmatch '^module-([0-9]|1[0-5])$' -or ($module.Attributes -band 1024) -or $module.Parent.FullName -ne $fresh.FullName){throw 'Unexpected fixture module'}
                    foreach($file in $module.GetFiles()){
                        if($file.Name -notmatch '^fixture-\d+\.bin$' -or ($file.Attributes -band 1024)){throw 'Unexpected module file'}
                        $file.Delete()
                    }
                    $module.Delete($false)
                }
            }
            foreach($file in $fresh.GetFiles()){
                if($file.Name -notmatch '^fixture-\d+\.bin$' -or ($file.Attributes -band 1024)){throw 'Unexpected source'}
                $file.Delete()
            }
            $fresh.Delete($false)
        }
    }
}
$results | Format-Table
foreach($group in ($results|Group-Object Method)){
    $v=@($group.Group.Seconds|Sort-Object)
    $median=($v[[Math]::Floor(($v.Count-1)/2)]+$v[[Math]::Floor($v.Count/2)])/2
    '{0}  {1} median {2:N3} s  {3:N2} MiB/s' -f $Case,$group.Name,$median,($total/1MB/$median)
    if($WarmOverlap -and $group.Name -ne 'Robocopy'){
        $c=@($group.Group.ConfirmSeconds|Sort-Object)
        $after=($c[[Math]::Floor(($c.Count-1)/2)]+$c[[Math]::Floor($c.Count/2)])/2
        '{0}  {1} ready-to-exit median {2:N3} s' -f $Case,$group.Name,$after
    }
}
$global:LASTEXITCODE=0
} finally {
    foreach($fixture in @($sourceRoot,$dst)){
        if($fixture){try { ClearFixture $fixture } catch { Write-Warning "Fixture retained: $fixture ($_)"}}
    }
}
