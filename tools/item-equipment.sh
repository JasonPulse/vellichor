#!/usr/bin/env bash
# Export the server's item_equipment table to data/item-equipment.json: { "itemId": [level, jobs, slot, su_level] }.
# jobs is the server's bitmask (bit n-1 = job n), slot its equipment-slot mask. Read-only against the homelab DB.
set -euo pipefail
out="$(dirname "$0")/../data/item-equipment.json"
kubectl exec -n homelab mariadb-sts-0 -- sh -c 'mariadb -N -B -uroot -p"$MARIADB_ROOT_PASSWORD" xidb -e "select itemId, level, jobs, slot, su_level from item_equipment order by itemId;"' \
  | python3 -I -c '
import json, sys
rows = {}
for line in sys.stdin:
    i, lvl, jobs, slot, su = line.split()
    rows[i] = [int(lvl), int(jobs), int(slot), int(su)]
json.dump(rows, sys.stdout, separators=(",", ":"))
' > "$out"
echo "wrote $(python3 -I -c "import json,sys; print(len(json.load(open(sys.argv[1]))))" "$out") items to $out"
