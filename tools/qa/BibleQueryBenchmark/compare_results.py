from pathlib import Path
import json
import statistics
import sys

folder = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path(__file__).resolve().parents[3] / "obj/bible-query-benchmark"
before = {case['name']: case for case in json.loads((folder / 'before.json').read_text('utf-8'))}
after = {case['name']: case for case in json.loads((folder / 'after.json').read_text('utf-8'))}
assert set(before) == set(after)
comparison = []
for name, original in before.items():
    current = after[name]
    for key in ('bookCount', 'chapterCount', 'verseCount', 'iterations', 'sourceSha256', 'dataSha256'):
        assert original[key] == current[key], (name, key)
    assert {sample['checksum'] for sample in original['samples']} == {sample['checksum'] for sample in current['samples']}
    result = {
        'name': name,
        'iterations': current['iterations'],
        'sourceAndCompleteDataHashUnchanged': True,
        'beforeMedianMilliseconds': statistics.median(sample['milliseconds'] for sample in original['samples']),
        'afterMedianMilliseconds': statistics.median(sample['milliseconds'] for sample in current['samples']),
        'beforeMedianAllocatedBytes': statistics.median(sample['allocatedBytes'] for sample in original['samples']),
        'afterMedianAllocatedBytes': statistics.median(sample['allocatedBytes'] for sample in current['samples']),
    }
    comparison.append(result)
    print(json.dumps(result, ensure_ascii=False))
(folder / 'comparison.json').write_text(json.dumps({'scope': 'Query-only microbenchmark; not an overall application speed guarantee.', 'results': comparison}, ensure_ascii=False, indent=2) + '\n', 'utf-8')
