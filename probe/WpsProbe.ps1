param(
    [switch]$TestNav,
    [switch]$TestPointer
)

$ErrorActionPreference = "Continue"
Write-Host "=== PPTBoard WPS/PowerPoint COM Probe ==="

foreach ($progId in @("PowerPoint.Application", "KWPP.Application")) {
    Write-Host "--- Testing $progId ---"
    try {
        $app = [System.Runtime.InteropServices.Marshal]::GetActiveObject($progId)
        if ($null -eq $app) {
            Write-Host "  GetActiveObject returned null"
            continue
        }
        Write-Host "  Attached: $($app.Name) Version=$($app.Version)"
        $showCount = 0
        try { $showCount = $app.SlideShowWindows.Count } catch { Write-Host "  SlideShowWindows error: $_" }
        Write-Host "  SlideShowWindows.Count = $showCount"

        if ($showCount -gt 0) {
            $win = $app.SlideShowWindows.Item(1)
            $view = $win.View
            Write-Host "  HWND = $($win.HWND)"
            Write-Host "  CurrentShowPosition = $($view.CurrentShowPosition)"
            Write-Host "  Slides.Count = $($win.Presentation.Slides.Count)"
            if ($TestNav) {
                $view.Next()
                Start-Sleep -Milliseconds 300
                Write-Host "  After Next(): pos=$($view.CurrentShowPosition)"
                $view.Previous()
                Start-Sleep -Milliseconds 300
                Write-Host "  After Previous(): pos=$($view.CurrentShowPosition)"
            }
            if ($TestPointer) {
                $view.PointerType = 2
                try { $view.PointerColor.RGB = 0x003539E5 } catch { Write-Host "  PointerColor error: $_" }
                Write-Host "  PointerType set to 2 (Pen): readback=$($view.PointerType)"
                Start-Sleep -Milliseconds 200
                $view.PointerType = 1
                Write-Host "  PointerType reset to 1 (Arrow): readback=$($view.PointerType)"
            }
        }
    } catch {
        Write-Host "  Not active / error: $($_.Exception.Message)"
    }
}
Write-Host "=== Probe Complete ==="
