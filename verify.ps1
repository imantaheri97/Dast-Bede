param([Parameter(Mandatory=$true)][string]$Received)
$ErrorActionPreference='Stop'
$missing=0
foreach($source in Get-ChildItem -LiteralPath "$PSScriptRoot\samples" -File){
    $target=Join-Path $Received $source.Name
    $result="MISSING"
    if(Test-Path -LiteralPath $target -PathType Leaf){
        $result="DIFFERENT"
        if((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash){$result="OK"}
    }
    if($result -ne 'OK'){$missing++}
    Write-Output "$result  $($source.Name)"
}
if($missing){throw "Some files are missing or different."}
