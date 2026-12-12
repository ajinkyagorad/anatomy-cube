import json, sys, urllib.request
def search(acc):
    q = {"query": {"type": "terminal", "service": "text", "parameters": {"attribute": "rcsb_polymer_entity_container_identifiers.reference_sequence_identifiers.database_accession", "operator": "exact_match", "value": acc}},
         "return_type": "entry", "request_options": {"sort": [{"sort_by": "rcsb_entry_info.resolution_combined", "direction": "asc"}], "paginate": {"start": 0, "rows": 6}}}
    r = urllib.request.urlopen(urllib.request.Request("https://search.rcsb.org/rcsbsearch/v2/query", data=json.dumps(q).encode(), headers={"Content-Type": "application/json"}), timeout=60)
    return [x["identifier"] for x in json.loads(r.read() or b'{"result_set":[]}').get("result_set", [])]
for gene, acc in [a.split(":") for a in sys.argv[1:]]:
    ids = search(acc); out = []
    for i in ids[:6]:
        d = json.loads(urllib.request.urlopen(f"https://data.rcsb.org/rest/v1/core/entry/{i}", timeout=60).read())
        out.append(f"{i} {d['struct']['title'][:60]} [{(d['rcsb_entry_info'].get('resolution_combined') or ['?'])[0]}] atoms={d['rcsb_entry_info'].get('deposited_atom_count')}")
    print(gene, acc, len(ids)); [print("   ", o) for o in out]
