# 一键发布：编译 → 单元测试 → 打 tag → 推送 GitHub/Gitee → 在两个仓库创建 Release 并上传 exe
# 用法：
#   $env:GITHUB_TOKEN = "<GitHub PAT，需 repo 权限>"
#   $env:GITEE_TOKEN  = "<Gitee 私人令牌，需 projects 权限>"
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 [-Notes "更新说明"] [-DryRun]
# 版本号取自 src/MaxDesktop.csproj 的 <Version>；-DryRun 只编译测试，不推送不发布。
param(
    [string]$Notes = "",
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$GitHubRepo = "gyl-coding/windows-max-desktop"
$GiteeRepo  = "gyl_coding/windows-max-desktop"
$GiteeUrl   = "https://gitee.com/$GiteeRepo.git"
$exe        = Join-Path $root "src\bin\Release\net48\MaxDesktop.exe"

function Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }
function Fail($msg) { Write-Host "错误：$msg" -ForegroundColor Red; exit 1 }

# ---------- 准备 ----------
$version = ([xml](Get-Content src\MaxDesktop.csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { Fail "csproj 中未找到 <Version>" }
$tag = "v$version"
$branch = (git rev-parse --abbrev-ref HEAD).Trim()

$dotnet = if ((& dotnet --list-sdks 2>$null)) { "dotnet" } else { Join-Path $env:USERPROFILE ".dotnet\dotnet.exe" }
if (-not (Get-Command $dotnet -ErrorAction SilentlyContinue)) { Fail "未找到 .NET SDK" }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"

if (git status --porcelain) {
    if ($DryRun) { Write-Host "提示：工作区有未提交改动（DryRun 继续）" -ForegroundColor Yellow }
    else { Fail "工作区有未提交改动，请先提交" }
}
if (-not $DryRun) {
    if (git tag -l $tag) { Fail "tag $tag 已存在，请先在 csproj 中升级 <Version>" }
    if (-not $env:GITHUB_TOKEN) { Fail "未设置 GITHUB_TOKEN" }
    if (-not $env:GITEE_TOKEN)  { Fail "未设置 GITEE_TOKEN" }
}

# ---------- 编译 + 测试 ----------
Step "编译 Release"
& $dotnet build src -c Release --nologo -v q
if ($LASTEXITCODE) { Fail "编译失败" }

Step "运行单元测试"
& $dotnet test tests --nologo -v q
if ($LASTEXITCODE) { Fail "单元测试未通过" }

$size = (Get-Item $exe).Length
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
Write-Host ("MaxDesktop.exe：{0:N1} KB  SHA256={1}" -f ($size / 1KB), $hash)

if ($DryRun) { Write-Host "`nDryRun 完成：未推送、未发布。" -ForegroundColor Green; exit 0 }

# ---------- 推送（先 GitHub 后 Gitee）----------
Step "打 tag $tag 并推送"
git tag -a $tag -m "Release $tag"
git push origin $branch; if ($LASTEXITCODE) { Fail "推送 GitHub 失败" }
git push origin $tag;    if ($LASTEXITCODE) { Fail "推送 GitHub tag 失败" }
$gitee = if (git remote | Select-String -Quiet "^gitee$") { "gitee" } else { $GiteeUrl }
git push $gitee $branch; if ($LASTEXITCODE) { Fail "推送 Gitee 失败" }
git push $gitee $tag;    if ($LASTEXITCODE) { Fail "推送 Gitee tag 失败" }

# ---------- 创建 Release 并上传 exe ----------
Add-Type -AssemblyName System.Net.Http
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$http = New-Object System.Net.Http.HttpClient
$http.DefaultRequestHeaders.UserAgent.ParseAdd("MaxDesktop-release")
$body = if ($Notes) { $Notes } else { "MaxDesktop $tag`n`nSHA256: ``$hash``" }

function Send($req) {
    $resp = $http.SendAsync($req).Result
    $text = $resp.Content.ReadAsStringAsync().Result
    if (-not $resp.IsSuccessStatusCode) { Fail "$($req.RequestUri) 返回 $([int]$resp.StatusCode)：$text" }
    return $text | ConvertFrom-Json
}

function Json($obj) {
    $c = New-Object System.Net.Http.StringContent(($obj | ConvertTo-Json), [Text.Encoding]::UTF8, "application/json")
    return $c
}

Step "创建 GitHub Release"
$req = New-Object System.Net.Http.HttpRequestMessage("POST", "https://api.github.com/repos/$GitHubRepo/releases")
$req.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", $env:GITHUB_TOKEN)
$req.Headers.Accept.ParseAdd("application/vnd.github+json")
$req.Content = Json @{ tag_name = $tag; name = $tag; body = $body }
$gh = Send $req

$req = New-Object System.Net.Http.HttpRequestMessage("POST", "https://uploads.github.com/repos/$GitHubRepo/releases/$($gh.id)/assets?name=MaxDesktop.exe")
$req.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", $env:GITHUB_TOKEN)
$req.Content = New-Object System.Net.Http.ByteArrayContent(, [IO.File]::ReadAllBytes($exe))
$req.Content.Headers.ContentType = "application/octet-stream"
$null = Send $req
Write-Host "GitHub：$($gh.html_url)"

Step "创建 Gitee Release"
$req = New-Object System.Net.Http.HttpRequestMessage("POST", "https://gitee.com/api/v5/repos/$GiteeRepo/releases")
$req.Content = Json @{ access_token = $env:GITEE_TOKEN; tag_name = $tag; name = $tag; body = $body; target_commitish = $branch }
$ge = Send $req

$form = New-Object System.Net.Http.MultipartFormDataContent
$form.Add((New-Object System.Net.Http.StringContent($env:GITEE_TOKEN)), "access_token")
$file = New-Object System.Net.Http.ByteArrayContent(, [IO.File]::ReadAllBytes($exe))
$file.Headers.ContentType = "application/octet-stream"
$form.Add($file, "file", "MaxDesktop.exe")
$req = New-Object System.Net.Http.HttpRequestMessage("POST", "https://gitee.com/api/v5/repos/$GiteeRepo/releases/$($ge.id)/attach_files")
$req.Content = $form
$null = Send $req
Write-Host "Gitee：https://gitee.com/$GiteeRepo/releases/tag/$tag"

Write-Host "`n发布完成：$tag" -ForegroundColor Green
