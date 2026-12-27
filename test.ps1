#requires -Version 7.0

<#
.SYNOPSIS
统一构建并测试 Windows 与 Android。默认增量构建，随后并行运行各套件。
.PARAMETER Suite
Host、Desktop、Plugins、Mobile，可用逗号分隔。默认全部。
.PARAMETER Filter
测试名的字面子串（.NET 完整名称或 Vitest 测试标题）。所有套件均未执行用例时失败。
.PARAMETER Contracts
运行跨端契约测试，按执行报告检查每个共享样本都有生产端与 Android 消费端的通过记录。
.PARAMETER NoBuild
复用已有 .NET 产物，跳过移动端类型检查。仅用于源码和配置均未变化时复测。
.PARAMETER BuildOnly
仅构建所选 .NET 项目、检查所选 Mobile 的类型。不生成 APK。
.PARAMETER Serial
按顺序运行各套件，不改变套件内部的并行设置。
.PARAMETER Configuration
指定 .NET 构建配置，默认 Debug。
.EXAMPLE
./test.ps1 -Contracts
.EXAMPLE
./test.ps1 -Suite Host,Plugins -Filter AudioDevice
.EXAMPLE
./test.ps1 -Suite Mobile -Filter 'system volume'
.EXAMPLE
./test.ps1 -BuildOnly -Configuration Release
.EXAMPLE
./test.ps1 -NoBuild -Configuration Release -Serial
.NOTES
同一工作区内的脚本实例自动排队，最多等待 120 秒。锁不覆盖直接启动的构建、发布或源码编辑。
#>
[CmdletBinding()]
param(
    [string[]]$Suite,
    [ValidatePattern('^[\p{L}\p{N}_.:/ -]+$')][string]$Filter,
    [switch]$Contracts,
    [switch]$NoBuild,
    [switch]$BuildOnly,
    [switch]$Serial,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
if ($Contracts) {
    if ($Suite -or $Filter -or $BuildOnly -or $NoBuild) { throw '-Contracts 需要重新构建并验证全部契约，不能指定套件、筛选或跳过步骤。' }
    $Filter = 'WireContract_'
}
if ($BuildOnly -and ($NoBuild -or $Filter)) { throw '-BuildOnly 不能与 -NoBuild 或 -Filter 一起使用。' }
# pwsh -File 从其他终端接收的逗号列表是一个字符串。
$known = 'Host', 'Desktop', 'Plugins', 'Mobile'
$selected = $Suite ? ($Suite -split ',').Trim() : $known
foreach ($name in $selected) {
    if ($name -notin $known) { throw "未知套件 '$name'，可选：$($known -join ', ')。" }
}
$dotnet = @($known | Where-Object { $_ -ne 'Mobile' -and $_ -in $selected })
$mobile = 'Mobile' -in $selected
$results = Join-Path $PSScriptRoot 'artifacts/tests'
$limit = $Serial ? 1 : 4

function Enter-TestLock {
    $path = Join-Path $results 'workspace.lock'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $waiting = $false
    while ($true) {
        try {
            return [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None')
        } catch [IO.IOException] {
            if (($_.Exception.HResult -band 0xffff) -ne 32) { throw }
            # 文件可长期保留；只有打开的独占句柄代表持锁。
            if (!$waiting) { Write-Host '当前工作区正在验证，等待释放锁…'; $waiting = $true }
            if ($timer.Elapsed.TotalSeconds -ge 120) { throw '等待工作区测试锁超时（120 秒）。' }
            Start-Sleep -Milliseconds 250
        }
    }
}

function Get-BuildTarget {
    if ($dotnet.Count -eq 1) { return $projects[$dotnet[0]] }
    if ($dotnet.Count -eq 3) { return 'EzWinCommand.sln' }

    # 解决方案路径相对 .slnf，项目路径相对 .sln。由一次 MSBuild 调度共享依赖。
    $path = Join-Path $results 'selected.slnf'
    $solution = @{
        path = [IO.Path]::GetRelativePath($results, (Join-Path $PSScriptRoot 'EzWinCommand.sln'))
        projects = @($projects.Values)
    }
    @{ solution = $solution } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $path -Encoding utf8
    return $path
}

function Assert-ContractCoverage($runs) {
    $samples = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests/contracts') -Filter '*.json' -File)
    if (!$samples.Count) { throw '未找到跨端契约样本。' }
    $providers = ($runs | Where-Object { $_.Suite -in 'Host', 'Plugins' }).Names
    $consumers = ($runs | Where-Object Suite -eq 'Mobile').Names
    foreach ($sample in $samples) {
        $pattern = '\bWireContract_' + [regex]::Escape($sample.BaseName) + '(?:\b|_)'
        if (!($providers -cmatch $pattern)) { throw "$($sample.Name) 缺少通过的 Host 或插件契约测试。" }
        if (!($consumers -cmatch $pattern)) { throw "$($sample.Name) 缺少通过的 Android 契约测试。" }
    }
    Write-Host "[跨端契约] $($samples.Count) 份样本均已通过双端验证。"
}

function Invoke-Batch([string[]]$Tasks) {
    $root = $PSScriptRoot
    $Tasks | ForEach-Object -ThrottleLimit $limit -Parallel {
        $ErrorActionPreference = 'Stop'
        $PSNativeCommandUseErrorActionPreference = $false
        $name = $_
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $passed = $failed = $skipped = 0
        $log = $null
        $names = @()
        try {
            Set-Location -LiteralPath $using:root
            if ($name -in 'Mobile', 'TypeCheck') { Set-Location mobile }
            switch ($name) {
                'Build' {
                    $log = dotnet build $using:target -c $using:Configuration --nologo -v:q 2>&1
                }
                'TypeCheck' {
                    $log = npm run typecheck 2>&1
                }
                'Mobile' {
                    $report = Join-Path $using:results 'Mobile.json'
                    [IO.File]::Delete($report)
                    $options = @('--reporter=default', '--reporter=json', '--outputFile=../artifacts/tests/Mobile.json')
                    if ($using:Filter) { $options += '--testNamePattern=' + ($using:Filter).Replace('.', '\.') }
                    $log = npm test -- @options 2>&1
                    if (![IO.File]::Exists($report)) { throw 'Vitest 未生成测试报告。' }
                    $counts = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
                    $passed = $counts.numPassedTests
                    $failed = $counts.numFailedTests
                    if ($using:checkContracts) {
                        $names = @($counts.testResults.assertionResults | Where-Object status -eq 'passed' | ForEach-Object title)
                    }
                    $skipped = $counts.numPendingTests + $counts.numTodoTests
                }
                default {
                    $report = Join-Path $using:results "$name.trx"
                    [IO.File]::Delete($report)
                    $options = @('--no-build', '-c', $using:Configuration, '--results-directory', $using:results,
                        '--logger', "trx;LogFileName=$name.trx", '--logger', 'console;verbosity=minimal')
                    if ($using:Filter) { $options += '--filter', "FullyQualifiedName~$using:Filter" }
                    $paths = $using:projects
                    $log = dotnet test $paths[$name] @options 2>&1
                    if (![IO.File]::Exists($report)) { throw 'VSTest 未生成测试报告。' }
                    $run = ([xml][IO.File]::ReadAllText($report)).TestRun
                    $counts = $run.ResultSummary.Counters
                    if ($using:checkContracts) {
                        $names = @($run.Results.UnitTestResult | Where-Object outcome -eq 'Passed' | ForEach-Object testName)
                    }
                    $passed = [int]$counts.passed
                    $failed = [int]$counts.failed
                    $skipped = [int]$counts.total - $passed - $failed
                }
            }
            $ok = $LASTEXITCODE -eq 0 -and $failed -eq 0
        } catch {
            $ok = $false
            $log = @($log) + $_.Exception.Message
        }
        $status = $ok ? '通过' : '失败'
        if ($name -notin 'Build', 'TypeCheck') {
            if ($ok -and !$passed) { $status = '未执行用例' }
            elseif ($ok) { $status = "通过 $passed" }
            else { $status = "执行失败（通过 $passed，失败 $failed）" }
            if ($skipped) { $status += "，跳过或未选中 $skipped" }
        }
        Write-Host ('[{0}] {1} {2:N1}s' -f $name, $status, $timer.Elapsed.TotalSeconds)
        if (!$ok) { Write-Host ($log -join "`n") }
        [pscustomobject]@{ Suite = $name; Names = $names; Ok = $ok; Passed = $passed; Failed = $failed; Skipped = $skipped }
    }
}

$checkContracts = $Contracts -or (!$Filter -and $mobile -and 'Host' -in $dotnet -and 'Plugins' -in $dotnet)
$null = [IO.Directory]::CreateDirectory($results)
$originalEncoding = [Console]::OutputEncoding
$lock = Enter-TestLock
try {
    # 并行任务捕获的 dotnet 和 npm 日志均为 UTF-8。
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $target = $null
    $projects = @{}
    foreach ($name in $dotnet) { $projects[$name] = "tests\EzWin.$name.Tests\EzWin.$name.Tests.csproj" }
    if ($NoBuild) {
        Write-Host '已指定 -NoBuild：复用现有产物，跳过构建和类型检查。'
    } else {
        $build = @()
        if ($dotnet.Count) { $target = Get-BuildTarget; $build += 'Build' }
        if ($mobile) { $build += 'TypeCheck' }
        $checks = @(Invoke-Batch $build)
        if ($checks.Count -ne $build.Count -or $checks.Ok -contains $false) { exit 1 }
    }
    if (!$BuildOnly) {
        $tests = $dotnet
        if ($mobile) { $tests += 'Mobile' }
        $runs = @(Invoke-Batch $tests)
        $passed = ($runs | Measure-Object Passed -Sum).Sum
        $failed = ($runs | Measure-Object Failed -Sum).Sum
        $skipped = ($runs | Measure-Object Skipped -Sum).Sum
        Write-Host ('合计：通过 {0}，失败 {1}，跳过或未选中 {2}，耗时 {3:N1}s' -f $passed, $failed, $skipped, $timer.Elapsed.TotalSeconds)
        if ($runs.Count -ne $tests.Count -or $runs.Ok -contains $false) { exit 1 }
        if ($passed -eq 0) { throw "未执行任何测试，请检查套件、筛选条件 '$Filter' 和用例的跳过条件。" }
        if ($checkContracts) { Assert-ContractCoverage $runs }
    }
} finally {
    $lock.Dispose()
    [Console]::OutputEncoding = $originalEncoding
}
