<#
.SYNOPSIS
  Zero-install preflight compiler for the Spacefarer mod scripts.

.DESCRIPTION
  Space Engineers compiles mod C# at load time with a bundled Roslyn and a
  reference set drawn from its Bin64 folder. This script mimics that closely
  enough to catch syntax errors, type errors, bad API usage and missing usings
  BEFORE launching the game.

  It loads the game's own Microsoft.CodeAnalysis(.CSharp).dll, parses every .cs
  file under the mod's script folder as C# 6 (the language version SE mods use),
  compiles them as a single library against every managed assembly in Bin64,
  and reports the diagnostics.

  This is NOT the SE whitelist analyzer - it will happily accept API that SE
  blocks for mods. Use the MDK2 project for whitelist checks. It is a fast
  "does it even compile against the real game assemblies" gate.

.NOTES
  Run with Windows PowerShell 5.1 (.NET Framework), which matches the Bin64
  assemblies:

      powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\preflight\Compile-ModScripts.ps1

  Exit code 0 = no errors, 1 = compile errors, 2 = script/setup failure.
#>
[CmdletBinding()]
param(
    # Folder containing the mod .cs files to compile. Defaults to <repo>\Data\Scripts.
    [string] $ScriptsPath,

    # Space Engineers Bin64 (the game install, not the Mod SDK).
    [string] $Bin64Path = 'C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers\Bin64',

    # SE mods use C# 6.
    [string] $LangVersion = 'CSharp6',

    # Show warnings in addition to errors.
    [switch] $IncludeWarnings
)

$ErrorActionPreference = 'Stop'

function Write-Section($text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }

try {
    $here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    if (-not $ScriptsPath) { $ScriptsPath = Join-Path $here '..\..\Data\Scripts' }
    $ScriptsPath = (Resolve-Path -LiteralPath $ScriptsPath).Path
    if (-not (Test-Path -LiteralPath $Bin64Path)) {
        Write-Host "Bin64 not found: $Bin64Path" -ForegroundColor Red
        Write-Host "Pass -Bin64Path pointing at your SpaceEngineers\Bin64 folder." -ForegroundColor Red
        exit 2
    }

    Write-Section "Environment"
    Write-Host "PowerShell   : $($PSVersionTable.PSVersion) ($($PSVersionTable.PSEdition))"
    Write-Host "Runtime      : $([System.Runtime.InteropServices.RuntimeInformation]::FrameworkDescription)"
    Write-Host "Scripts path : $ScriptsPath"
    Write-Host "Bin64 path   : $Bin64Path"

    if ($PSVersionTable.PSEdition -eq 'Core') {
        Write-Host ''
        Write-Host "WARNING: running on PowerShell Core (.NET). The Bin64 assemblies target" -ForegroundColor Yellow
        Write-Host "         .NET Framework; loading them here may fail. Prefer powershell.exe (5.1)." -ForegroundColor Yellow
    }

    # --- Resolve Bin64 dependencies on demand (Roslyn pulls in Immutable, Metadata, ...) ---
    $script:Bin64 = $Bin64Path
    $resolver = {
        param($sender, $eventArgs)
        $name = (New-Object System.Reflection.AssemblyName($eventArgs.Name)).Name
        $candidate = Join-Path $script:Bin64 "$name.dll"
        if (Test-Path -LiteralPath $candidate) {
            try { return [System.Reflection.Assembly]::LoadFrom($candidate) } catch { return $null }
        }
        return $null
    }
    [System.AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)

    Write-Section "Loading Roslyn from Bin64"
    $roslyn = @(
        'Microsoft.CodeAnalysis.dll'
        'Microsoft.CodeAnalysis.CSharp.dll'
    )
    foreach ($r in $roslyn) {
        $p = Join-Path $Bin64Path $r
        if (-not (Test-Path -LiteralPath $p)) { throw "Missing $r in Bin64 - cannot run preflight." }
        $asm = [System.Reflection.Assembly]::LoadFrom($p)
        Write-Host ("  {0}  {1}" -f $asm.GetName().Name, $asm.GetName().Version)
    }

    # --- Gather source files ---
    Write-Section "Source files"
    $sources = Get-ChildItem -LiteralPath $ScriptsPath -Recurse -Filter *.cs -File |
               Sort-Object FullName
    if (-not $sources) { throw "No .cs files found under $ScriptsPath" }
    foreach ($s in $sources) { Write-Host "  $($s.FullName.Substring($ScriptsPath.Length).TrimStart('\'))" }

    $parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion(
        [Microsoft.CodeAnalysis.CSharp.LanguageVersion]::$LangVersion)

    $trees = New-Object 'System.Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]'
    foreach ($s in $sources) {
        $text = [System.IO.File]::ReadAllText($s.FullName)
        $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
            $text, $parseOptions, $s.FullName, [System.Text.Encoding]::UTF8)
        $trees.Add($tree)
    }

    # --- Metadata references: every managed dll in Bin64 + core framework assemblies ---
    Write-Section "Building reference set"
    $refs = New-Object 'System.Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]'
    $refCount = 0
    $skipped = 0
    foreach ($dll in Get-ChildItem -LiteralPath $Bin64Path -Filter *.dll -File) {
        try {
            # Throws BadImageFormatException for native (non-managed) DLLs.
            [void][System.Reflection.AssemblyName]::GetAssemblyName($dll.FullName)
        } catch {
            $skipped++
            continue
        }
        $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($dll.FullName))
        $refCount++
    }
    # Core .NET Framework assemblies (not shipped in Bin64) - resolve via known types.
    $fxTypes = @(
        [object]                              # mscorlib
        [System.Uri]                          # System
        [System.Linq.Enumerable]              # System.Core
        [System.Xml.XmlDocument]              # System.Xml
        [System.Xml.Linq.XDocument]           # System.Xml.Linq
        [System.Data.DataSet]                 # System.Data
        [System.Runtime.Serialization.DataContractSerializer]  # System.Runtime.Serialization
    )
    foreach ($t in $fxTypes) {
        $loc = $t.Assembly.Location
        if ($loc -and (Test-Path -LiteralPath $loc)) {
            $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($loc))
            $refCount++
        }
    }
    Write-Host "  $refCount references ($skipped Bin64 files skipped as non-managed)"

    # --- Compile ---
    Write-Section "Compiling"
    $compOptions = New-Object Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(
        [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
    $compOptions = $compOptions.WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Debug)
    $compOptions = $compOptions.WithPlatform([Microsoft.CodeAnalysis.Platform]::X64)
    # SE hides a few noisy warnings; keep it quiet but not silent.
    $compOptions = $compOptions.WithWarningLevel(4)

    $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
        'Spacefarer.Preflight', $trees, $refs, $compOptions)

    $ms = New-Object System.IO.MemoryStream
    $result = $compilation.Emit($ms)
    $ms.Dispose()

    $diags = $result.Diagnostics
    $errors   = @($diags | Where-Object { $_.Severity -eq [Microsoft.CodeAnalysis.DiagnosticSeverity]::Error })
    $warnings = @($diags | Where-Object { $_.Severity -eq [Microsoft.CodeAnalysis.DiagnosticSeverity]::Warning })

    function Format-Diag($d) {
        $loc = $d.Location
        if ($loc -and $loc.IsInSource) {
            $span = $loc.GetLineSpan()
            $file = Split-Path -Leaf $span.Path
            $line = $span.StartLinePosition.Line + 1
            $col  = $span.StartLinePosition.Character + 1
            return ("  {0}({1},{2}): {3} {4}: {5}" -f $file, $line, $col, $d.Severity.ToString().ToLower(), $d.Id, $d.GetMessage())
        }
        return ("  {0} {1}: {2}" -f $d.Severity.ToString().ToLower(), $d.Id, $d.GetMessage())
    }

    if ($IncludeWarnings -and $warnings.Count) {
        Write-Section "Warnings ($($warnings.Count))"
        $warnings | ForEach-Object { Write-Host (Format-Diag $_) -ForegroundColor DarkYellow }
    }

    # The one language element the game's mod whitelist prohibits for mods (VRage.Scripting
    # WhitelistDiagnosticAnalyzer: PragmaWarningDirectiveTrivia). A plain compile accepts it and
    # MDK2's analyzers did not flag it; the game then refuses the whole mod at load with no popup
    # (2026-10-24), so it is an error here.
    $prohibited = New-Object System.Collections.Generic.List[string]
    foreach ($t in $trees) {
        $n = 0
        foreach ($line in $t.GetText([System.Threading.CancellationToken]::None).Lines) {
            $n++
            if ($line.ToString() -match '^\s*#\s*pragma\s+warning') {
                $prohibited.Add(("  {0}({1}): error HH-WHITELIST: the language element '#pragma warning' is prohibited in a mod" -f (Split-Path -Leaf $t.FilePath), $n))
            }
        }
    }
    if ($prohibited.Count) {
        Write-Section "Prohibited by the game's mod whitelist ($($prohibited.Count))"
        $prohibited | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        Write-Host ''
        Write-Host "PREFLIGHT FAILED: $($errors.Count + $prohibited.Count) error(s)." -ForegroundColor Red
        exit 1
    }

    if ($errors.Count) {
        Write-Section "Errors ($($errors.Count))"
        $errors | ForEach-Object { Write-Host (Format-Diag $_) -ForegroundColor Red }
        Write-Host ''
        Write-Host "PREFLIGHT FAILED: $($errors.Count) error(s)." -ForegroundColor Red
        exit 1
    }

    Write-Host ''
    Write-Host "PREFLIGHT OK: 0 errors, $($warnings.Count) warning(s)." -ForegroundColor Green
    exit 0
}
catch {
    Write-Host ''
    Write-Host "PREFLIGHT SCRIPT ERROR: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace -ForegroundColor DarkGray
    exit 2
}
