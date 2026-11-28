param([string]$Installer,[switch]$Bootstrap)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
function Find-Button([string]$name,[string]$id) {
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    $tree=[System.Windows.Automation.TreeScope]
    $windows=$root.FindAll($tree::Children,[System.Windows.Automation.Condition]::TrueCondition)
    foreach($window in $windows) {
        if($window.Current.Name -ne 'סטודיו HTML'){continue}
        $buttons=$window.FindAll($tree::Descendants,[System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
        foreach($button in $buttons) {
            if(($name -and $button.Current.Name -eq $name) -or ($id -and $button.Current.AutomationId -eq $id)){return $button}
        }
    }
}
function Press($button) {
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
if($Bootstrap) {$p=Start-Process $Installer -PassThru}
else {$p=Start-Process msiexec.exe -ArgumentList ('/i "'+$Installer+'" /l*v "'+$env:RUNNER_TEMP+'\studio-ui.log"') -PassThru}
$end=(Get-Date).AddSeconds(90)
while((Get-Date) -lt $end) {
    $finish=Find-Button 'סיום' ''
    if($finish) {
        $launch=Find-Button 'פתח עכשיו' ''
        if(!$launch){throw 'Launch button missing'}
        Press $finish
        if(!$p.WaitForExit(30000) -or $p.ExitCode){throw 'Installer did not exit successfully'}
        Write-Output 'Verified completion and launch buttons'
        return
    }
    if($Bootstrap){$ok=Find-Button '' '1';if($ok){Press $ok}}
    if($p.HasExited){break}
    Start-Sleep -Milliseconds 250
}
if(Test-Path "$env:RUNNER_TEMP/studio-ui.log"){Get-Content "$env:RUNNER_TEMP/studio-ui.log" -Tail 45}
throw 'Installer completion dialog missing'
