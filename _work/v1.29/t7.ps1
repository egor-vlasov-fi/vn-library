param([string]$Win = "4080,1130,1440,880", [string]$Tag = "h")
. "C:\Claude Projects\VN\_work\v1.29\h.ps1"
$D = Prof "p-t7" "--queue 2 --motion Full --recent 5"
python -c @"
import json
d=r'$D'
lib=json.load(open(d+r'\library.json',encoding='utf-8-sig'))
sc=json.load(open(d+r'\preview-data.json',encoding='utf-8-sig'))
ids=[e['id'] for e in lib['entries']]
items=sc['collections']['items']
items.append({'id':'c0000000-0000-4000-8000-000000000001','name':'Weekend','entries':ids[:2],'createdUtc':'2026-11-30T09:00:00Z'})
items.append({'id':'c0000000-0000-4000-8000-000000000002','name':'Old list','entries':ids[2:4]})
json.dump(sc,open(d+r'\preview-data.json','w',encoding='utf-8'),indent=1)
"@
function Pins { $s = Get-Content "$D\preview-data.json" -Raw | ConvertFrom-Json; "pins=" + ($s.settings.app.values.pinnedCollections -join ',') + " sort=" + $s.settings.app.values.collectionSort + " collections=" + (($s.collections.items | ForEach-Object name) -join '|') }
$p = Start-VND -Data $D -Tv -DryRun -Window $Win
Start-Sleep 3
Send-DNav $p PrevTab 1500; "LB: " + (F $p); Shot $p "$Tag-01-overview"
Send-DText $p 4 "focus:Weekend*" 500; "focus: " + (F $p)
Send-DNav $p Details 900; "Y: " + (F $p); Shot $p "$Tag-02-menu-weekend"
Send-DText $p 4 "focus:Pin Weekend" 400; Send-DNav $p Accept 1200; "Pin: " + (F $p); Pins
Shot $p "$Tag-03-pinned"
Send-DText $p 4 "focus:Sort collections*" 400; Send-DNav $p Accept 1200; "Sort: " + (F $p); Pins; Shot $p "$Tag-04-sorted"
Send-DText $p 4 "focus:Smart collections*" 400; Send-DNav $p Accept 1200; "Section: " + (F $p); Shot $p "$Tag-05-smart-open"
Send-DText $p 4 "focus:Reading,*" 400; Send-DNav $p Details 900; "Y on Reading: " + (F $p); Shot $p "$Tag-06-menu-builtin"
Send-DNav $p Back 900; "B: " + (F $p)
Send-DNav $p Accept 1500; "A Reading: " + (F $p); Send-DNav $p Back 1500; "B from collection: " + (F $p)
Send-DText $p 4 "focus:Old list*" 400; Send-DNav $p Details 900; Send-DText $p 4 "focus:Delete Old list" 400; Send-DNav $p Accept 900; "Delete…: " + (F $p); Shot $p "$Tag-07-confirm"
Send-DNav $p Back 900; "B (keep): " + (F $p)
Send-DNav $p Details 900; Send-DText $p 4 "focus:Delete Old list" 400; Send-DNav $p Accept 900; Send-DText $p 4 "focus:Delete Old list" 400; Send-DNav $p Accept 1300; "Deleted: " + (F $p); Pins
Shot $p "$Tag-08-after-delete"
Stop-VND $p
"errors: " + (Errs $p)
