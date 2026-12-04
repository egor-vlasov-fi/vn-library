param([string]$Exe = "C:\Claude Projects\VN\publish\VNLibrary-win-x64-v1.36.0-preview\VNLibrary.exe", [string]$Tag = "a")
# v1.37 Steam + Want to read: STEINS;GATE saved (custom poster) → its Steam edition installed (synthetic Steam root, second library)
# → import from the saved title → Update from VNDB x2 → restart → second library missing → reinstalled. DryRun: nothing launches.
. "C:\Claude Projects\VN\_work\v1.37\h.ps1"
python "$S\mksteam.py" | Out-Null
$D = Prof "p-st1-$Tag" "--steamroot steam-fake --wantposter v2002 --lastpage Want"
$out = New-Object System.Collections.Generic.List[string]
function O($s) { $out.Add($s) }
function Logs($pat, $n = 1) { (Log-DTail $p $n $pat) | ForEach-Object { O ("   " + ($_ -replace '^.*\[(INFO|WARN|ERROR)\] ', '')) } }
function Lib { Get-Content "$D\library.json" -Raw | ConvertFrom-Json }
function Side { Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json }
function State($label) {
    $sg = @((Lib).entries | Where-Object { $_.steamAppId -eq 412830 })
    $w = (Side).wantToRead.items | Where-Object { $_.vnId -eq 'v2002' }
    O ("[$label] Steam S;G entries: $($sg.Count) ids=$(($sg | ForEach-Object id) -join ',') fav=$(($sg | ForEach-Object favorite) -join ',') status=$(($sg | ForEach-Object readingStatus) -join ',')")
    O ("[$label] saved v2002: present=$([bool]$w) poster=$($w.posterArt.file) posterFile=$(Test-Path (Join-Path $D ([string]$w.posterArt.file))) cover=$($w.coverFile) linked=$(($w.linkedEntries) -join ',') total saved=$(@((Side).wantToRead.items).Count) entries=$(@((Lib).entries).Count)")
    O ("[$label] S;G 0 / same-name entries: $(@((Lib).entries | Where-Object { $_.steamAppId -in 825630, 999001 }).Count)")
}
function Start1 { $script:p = Start-VND -Data $D -Tv -DryRun -Exe $Exe -Window "100,100,1440,880"; Start-Sleep 3; Send-DNav $p NextTab 1800 }
function FindSG {
    for ($i = 0; $i -lt 30 -and -not ((F $p) -match "'STEINS;GATE\."); $i++) { Send-DNav $p Right 300 }
    O ("focus: " + (F $p)); Logs "showing v2002" 1
}
# --- run 1: installed, not imported ---
Start1; FindSG; Shot $p "st1-$Tag-01-installed"
Send-DText $p 4 "click:TvWantPrimary" 2500; Logs "Steam (import|scan)|Want to read: import" 3; Shot $p "st1-$Tag-02-dialog"
Send-DText $p 4 "click:ImportButton" 2500; Logs "Steam import|Imported|linked|Want to read: AppID" 4
O ("after import focus: " + (F $p)); Logs "showing v2002" 1; Shot $p "st1-$Tag-03-imported"
Send-DText $p 4 "click:TvWantRefresh" 6000; Logs "details for v2002|Want to read: (updated|saved) v2002" 2
Send-DText $p 4 "click:TvWantRefresh" 6000; Logs "details for v2002|Want to read: (updated|saved) v2002" 2
Stop-VND $p; State "after import + 2 updates"
# user data on the imported edition (as if set in the app), plus a Play Next item and a tag: must survive everything below
$sgid = ((Lib).entries | Where-Object { $_.steamAppId -eq 412830 } | Select-Object -First 1).id
if ($sgid) {
    python -c "import json,sys;p=sys.argv[1];d=json.load(open(p,encoding='utf-8-sig'));[e.update({'favorite':True,'readingStatus':'Reading'}) for e in d['entries'] if e.get('steamAppId')==412830];json.dump(d,open(p,'w',encoding='utf-8'),indent=2)" "$D\library.json"
    python -c "import json,sys;p=sys.argv[1];i=sys.argv[2];d=json.load(open(p,encoding='utf-8-sig'));d['playNext']={'items':[{'id':i,'title':'STEINS;GATE','edition':'Steam','addedUtc':'2026-12-04T01:00:00Z'}],'savedUtc':'2026-12-04T01:00:00Z'};d.setdefault('tags',{'items':[]})['items'].append({'id':'a0000000-0000-4000-8000-0000000000aa','name':'test tag','createdUtc':'2026-12-04T01:00:00Z','entries':[i]});json.dump(d,open(p,'w',encoding='utf-8'),indent=1)" "$D\preview-data.json" $sgid
}
# --- run 2: restart (still installed) ---
Start1; FindSG; Shot $p "st1-$Tag-04-restart"
Send-DText $p 4 "click:TvWantPrimary" 2500; Logs "showing library edition|Want to read: (import|AppID)" 2; O ("primary → focus: " + (F $p))
Stop-VND $p; State "restart"
# --- run 3: the second Steam library is unavailable ---
python "$S\mksteam.py" --ext-missing | Out-Null
Start1; FindSG; Shot $p "st1-$Tag-05-lib-missing"; Stop-VND $p; State "library missing"
# --- run 4: reinstalled ---
python "$S\mksteam.py" | Out-Null
Start1; FindSG; Stop-VND $p; State "reinstalled"
$side = Side
O ("Play Next: " + (($side.playNext.items | ForEach-Object { "$($_.title)/$($_.id)" }) -join ', '))
O ("test tag entries: " + ((($side.tags.items | Where-Object name -eq 'test tag').entries) -join ','))
$out; "errors: " + (Errs $p)
