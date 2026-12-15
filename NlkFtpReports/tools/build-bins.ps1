<#
.SYNOPSIS
    Converts the exported "BANCNET BIN RANGES.xlsx - Sheet1.csv" into the small,
    normalized Data/bins.csv consumed by BinService at application startup.

.DESCRIPTION
    The source workbook has several sections, each with a different column layout,
    merged/blank bank cells, multi-line cells and BIN ranges. This script flattens
    all of that into one row per BIN prefix:

        Bin,Bank,Mnemonic,CardName,CardType,Section

    Bin is the first 6 digits of the source BIN (or the whole value when shorter).
    Banks/cards/types are aggregated per prefix, with BancNet rows taking priority.

    Also writes Data/bins.xlsx with every column formatted as Text ("@") so Excel
    shows leading zeros (e.g. 011300) instead of coercing them away on open.

    Re-run after replacing Data/BANCNET BIN RANGES.csv with a fresh export:
        powershell -ExecutionPolicy Bypass -File tools/build-bins.ps1
#>
[CmdletBinding()]
param(
    [string]$Source,
    [string]$Output
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Source) { $Source = Join-Path $scriptDir '..\Data\BANCNET BIN RANGES.csv' }
if (-not $Output) { $Output = Join-Path $scriptDir '..\Data\bins.csv' }

# The first workbook row is all commas, so give Import-Csv explicit headers.
$headers = 0..11 | ForEach-Object { "c$_" }
$rows = Import-Csv -LiteralPath $Source -Encoding UTF8 -Header $headers

function Split-Cells([string]$value) {
    if ([string]::IsNullOrWhiteSpace($value)) { return @() }
    return @($value -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
}

function Get-Bins([string]$value) {
    $result = [System.Collections.Generic.List[string]]::new()
    if ([string]::IsNullOrWhiteSpace($value)) { return $result }

    foreach ($part in ($value -split "`n")) {
        $p = $part.Trim()
        if ($p -eq '' -or $p -eq '-' -or $p -match 'dummy|attached|defined|not in prod') { continue }

        # Expand shorthand ranges: 421433 - 34, 364704 to 08, 365197 to 365206.
        if ($p -match '^(\d{4,10})\s*(?:-|–|—|to)\s*(\d{2,10})$') {
            $startStr = $Matches[1]
            $endStr = $Matches[2]
            if ($endStr.Length -lt $startStr.Length) {
                $endStr = $startStr.Substring(0, $startStr.Length - $endStr.Length) + $endStr
            }
            $start = [int64]$startStr
            $end = [int64]$endStr
            if ($end -ge $start -and ($end - $start) -le 1000) {
                # Keep the source digit count so leading zeros (e.g. 011300) survive.
                $format = 'D' + $startStr.Length
                for ($n = $start; $n -le $end; $n++) { $result.Add($n.ToString($format)) }
                continue
            }
        }

        # Otherwise collect every 4-10 digit run in the cell (handles the rows
        # where several BINs are packed into one quoted, multi-line cell).
        foreach ($m in [regex]::Matches($p, '\d{4,10}')) { $result.Add($m.Value) }
    }
    return $result
}

function Normalize-Bin([string]$bin) {
    if ($bin.Length -ge 6) { return $bin.Substring(0, 6) }
    return $bin
}

function Add-Value([hashtable]$set, [string]$value, [int]$limit) {
    $value = $value.Trim()
    if ($value -eq '' -or $value -eq '-') { return }
    if (-not $set.ContainsKey($value)) { $set[$value] = $true }
}

function Join-Limited([hashtable]$set, [int]$limit) {
    $keys = @($set.Keys | Sort-Object)
    if ($keys.Count -gt $limit) { $keys = $keys[0..($limit - 1)] }
    return ($keys -join ' / ')
}

# key -> [pscustomobject] with ordered, de-duplicated sets
$map = @{}
$section = ''
$lastBank = ''
$lastMnemonic = ''
$added = 0
$skipped = 0

foreach ($r in $rows) {
    $c0 = [string]$r.c0
    $c1 = [string]$r.c1

    # Section markers are header rows only. Anchoring matters: the main
    # BancNet table has a data row starting "UnionPay International" which
    # must NOT switch the parser to the UnionPay column layout.
    if ($c0 -match '^G\.1\.1' -or $c0 -match 'BancNet Bank Codes') {
        $section = 'BancNet'; $lastBank = ''; $lastMnemonic = ''; continue
    }
    if ($c0 -match '^G\.1\.3' -or $c0 -match '^Expressnet\s+Codes') {
        $section = 'Expressnet'; $lastBank = ''; $lastMnemonic = ''; continue
    }
    if ($c0 -match '^HSBC Local BINs') { $section = 'HSBC'; $lastBank = ''; $lastMnemonic = ''; continue }
    if ($c0 -match '^NYCE BINs') { $section = 'NYCE'; continue }
    if ($c0 -match '^G\.1\.4' -or $c0 -match '^UnionPay International BINs') {
        $section = 'UnionPay'; $lastBank = ''; $lastMnemonic = ''; continue
    }
    if ($c0 -match '^G\.1\.\d|Table of Bank Codes') { $section = ''; continue }
    # Rows with a blank bank cell still carry a BIN (Expressnet uses c4, BancNet
    # uses c5), so don't skip them here — Get-Bins decides below.

    $bank = ''
    $mnemonic = ''
    $binCell = ''
    $cardCell = ''
    $typeCell = ''

    switch ($section) {
        'BancNet' {
            if ($c0.Trim() -eq 'Bank' -or [string]$r.c2 -eq 'Length') { continue }
            $bank = $c0.Trim(); $mnemonic = $c1.Trim()
            $binCell = [string]$r.c5; $cardCell = [string]$r.c7; $typeCell = [string]$r.c8
        }
        'Expressnet' {
            if ($c0.Trim() -eq 'BANK') { continue }
            $bank = $c0.Trim(); $mnemonic = $c1.Trim()
            $binCell = [string]$r.c4; $cardCell = ''; $typeCell = [string]$r.c6
        }
        'HSBC' {
            if ($c0.Trim() -eq 'BANK') { continue }
            $bank = $c0.Trim(); $mnemonic = ''
            $binCell = [string]$r.c3; $cardCell = [string]$r.c5; $typeCell = [string]$r.c6
        }
        'UnionPay' {
            if ($c0.Trim() -eq 'Dummy' -or $c0.Trim() -eq 'Bank Name') { continue }
            $bank = ([string]$r.c7).Trim(); $mnemonic = $c1.Trim()
            $binCell = [string]$r.c5; $cardCell = ''; $typeCell = [string]$r.c2
            if ($typeCell -eq 'C') { $typeCell = 'Credit' }
            elseif ($typeCell -eq 'D') { $typeCell = 'Debit' }
        }
        default { continue } # NYCE has no issuing-bank column; skip it.
    }

    if ($bank) { $lastBank = $bank }
    if ($mnemonic) { $lastMnemonic = $mnemonic }
    if (-not $bank) { $bank = $lastBank }
    if (-not $mnemonic) { $mnemonic = $lastMnemonic }

    $bins = @(Get-Bins $binCell)
    if ($bins.Count -eq 0) { continue }

    $cards = @(Split-Cells $cardCell)
    $types = @(Split-Cells $typeCell)

    for ($i = 0; $i -lt $bins.Count; $i++) {
        $key = Normalize-Bin $bins[$i]
        if ($key.Length -lt 4) { $skipped++; continue }

        if (-not $map.ContainsKey($key)) {
            $map[$key] = [pscustomobject]@{
                Bank = @{}; Mnemonic = @{}; Card = @{}; Type = @{}; Section = $section
            }
        }
        $entry = $map[$key]
        Add-Value $entry.Bank $bank 3
        Add-Value $entry.Mnemonic $mnemonic 3
        if ($cards.Count -gt 0) { Add-Value $entry.Card $cards[$i % $cards.Count] 4 }
        if ($types.Count -gt 0) { Add-Value $entry.Type $types[$i % $types.Count] 3 }
        $added++
    }
}

$outputRows = foreach ($key in ($map.Keys | Sort-Object)) {
    $e = $map[$key]
    [pscustomobject]@{
        Bin       = $key
        Bank      = Join-Limited $e.Bank 3
        Mnemonic  = Join-Limited $e.Mnemonic 3
        CardName  = Join-Limited $e.Card 4
        CardType  = Join-Limited $e.Type 3
        Section   = $e.Section
    }
}

$outputRows | Export-Csv -LiteralPath $Output -NoTypeInformation -Encoding UTF8
Write-Host "Generated $($outputRows.Count) BIN prefixes from $added entries ($skipped skipped) -> $Output"

# Excel-friendly companion: every cell is formatted as Text before values are
# written, so opening the file never strips leading zeros from the Bin column.
$xlsx = Join-Path (Split-Path -Parent $Output) 'bins.xlsx'
$excel = $null
$wb = $null
$ws = $null
try {
    $excel = New-Object -ComObject Excel.Application
    $excel.Visible = $false
    $excel.DisplayAlerts = $false
    $wb = $excel.Workbooks.Add()
    $ws = $wb.Worksheets.Item(1)
    $ws.Name = 'BINs'
    $ws.Columns.Item(1).NumberFormat = '@'
    $ws.Columns.Item(2).NumberFormat = '@'
    $ws.Columns.Item(3).NumberFormat = '@'
    $ws.Columns.Item(4).NumberFormat = '@'
    $ws.Columns.Item(5).NumberFormat = '@'
    $ws.Columns.Item(6).NumberFormat = '@'

    $header = @('Bin', 'Bank', 'Mnemonic', 'CardName', 'CardType', 'Section')
    for ($j = 0; $j -lt $header.Count; $j++) { $ws.Cells.Item(1, $j + 1).Value2 = $header[$j] }

    $row = 2
    foreach ($o in $outputRows) {
        $ws.Cells.Item($row, 1).Value2 = [string]$o.Bin
        $ws.Cells.Item($row, 2).Value2 = [string]$o.Bank
        $ws.Cells.Item($row, 3).Value2 = [string]$o.Mnemonic
        $ws.Cells.Item($row, 4).Value2 = [string]$o.CardName
        $ws.Cells.Item($row, 5).Value2 = [string]$o.CardType
        $ws.Cells.Item($row, 6).Value2 = [string]$o.Section
        $row++
    }
    $ws.Columns.Item(1).ColumnWidth = 12
    $ws.Columns.Item(2).ColumnWidth = 34
    $ws.Columns.Item(3).ColumnWidth = 14
    $ws.Columns.Item(4).ColumnWidth = 34
    $ws.Columns.Item(5).ColumnWidth = 18
    $ws.Columns.Item(6).ColumnWidth = 14
    $wb.SaveAs($xlsx, 51) # xlOpenXMLWorkbook
    $wb.Close($false)
    Write-Host "Wrote Excel text-formatted copy -> $xlsx"
}
catch {
    Write-Warning "Could not create $xlsx : $($_.Exception.Message)"
}
finally {
    if ($ws)  { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($ws) }
    if ($wb)  { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($wb) }
    if ($excel) {
        $excel.Quit()
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($excel)
    }
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
}
