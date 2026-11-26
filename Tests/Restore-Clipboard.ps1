# Puts Back Whatever Was Copied Before The Test's Code
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$clipboard = [Windows.ApplicationModel.DataTransfer.Clipboard, Windows.ApplicationModel.DataTransfer, ContentType = WindowsRuntime]
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq "AsTask" -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
function Wait-Operation($operation, [Type]$resultType) {
    $task = $asTask.MakeGenericMethod($resultType).Invoke($null, @($operation))
    $task.Wait(-1) | Out-Null
    $task.Result
}

# The Code Reaches The History A Moment After The Copy
for ($tries = 0; $tries -lt 10; $tries++) {
    $items = @((Wait-Operation ($clipboard::GetHistoryItemsAsync()) ([Windows.ApplicationModel.DataTransfer.ClipboardHistoryItemsResult])).Items)
    $newest = if ($items.Count -gt 0 -and $items[0].Content.Contains("Text")) { Wait-Operation ($items[0].Content.GetTextAsync()) ([string]) }
    if ($newest -match '^\d{9}$') { break }
    Start-Sleep -Milliseconds 200
}
if ($newest -notmatch '^\d{9}$') { throw "The Newest Item Is Not The Test's Code" }

# Theirs Back On Top, The Code Gone From The History
if ($items.Count -gt 1) { $clipboard::SetHistoryItemAsContent($items[1]) | Out-Null } else { $clipboard::Clear() }
$clipboard::DeleteItemFromHistory($items[0]) | Out-Null
