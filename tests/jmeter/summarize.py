"""Summarize measured JTL evidence, keeping security compliance separate from speed."""
import csv
import json
import math
import statistics
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
RESULTS = REPO / 'artifacts/requirement-1/results'


def rows(path, prefix):
    with path.open(encoding='utf-8-sig', newline='') as stream:
        return [row for row in csv.DictReader(stream) if row['label'].startswith(prefix)]


def percentile(values, proportion):
    ordered = sorted(values)
    return ordered[max(0, math.ceil(len(ordered) * proportion) - 1)] if ordered else None


def performance(path):
    samples = rows(path, 'PERF ')
    times = [int(row['elapsed']) for row in samples]
    start = min(int(row['timeStamp']) for row in samples)
    end = max(int(row['timeStamp']) + int(row['elapsed']) for row in samples)
    return {'file': path.name, 'samples': len(samples), 'failures': sum(row['success'] != 'true' for row in samples),
            'mean_ms': statistics.mean(times), 'p50_ms': percentile(times, .5), 'p95_ms': percentile(times, .95),
            'p99_ms': percentile(times, .99), 'duration_ms': end - start,
            'throughput_per_second': len(samples) * 1000 / (end - start)}


def security(path):
    samples = rows(path, 'SEC ')
    check = lambda field: sum(row.get(field) == 'true' for row in samples)
    applicable_schema = [row for row in samples if row.get('schema_ok') != 'not_applicable']
    return {'file': path.name, 'samples': len(samples), 'passed': check('success'),
            'pass_percent': check('success') / len(samples) * 100,
            'correct_status': check('status_ok'), 'correct_headers': check('headers_ok'),
            'problem_schema_passed': sum(row.get('schema_ok') == 'true' for row in applicable_schema),
            'problem_schema_total': len(applicable_schema),
            'cases': [{key: row.get(key) for key in ['label', 'responseCode', 'expected_code', 'success', 'status_ok', 'schema_ok', 'headers_ok', 'failureMessage']} for row in samples]}


summary = {'method': {'baseline_commit': '584b389f97f9c4b39ddf6cd0e5688a9789bc400e',
    'performance_endpoint': 'GET /api/v1/orders?page=1&pageSize=20',
    'threads': 10, 'loops_per_thread': 50, 'ramp_seconds': 2, 'warmup_samples_per_run': 30,
    'percentile_method': 'nearest rank; improvements use median of per-run metrics',
    'security_definition': 'Compliance with the selected new contract; not a whole-application security score',
    'environment': 'Two isolated Debug Kestrel processes, same Windows host, same existing PostgreSQL/replica/Redis; RabbitMQ connection disabled equally; bypasses Nginx'},
    'security': {}, 'performance': {}}
for label in ['before', 'after']:
    path = RESULTS / f'{label}-s1-security.jtl'
    if path.exists():
        summary['security'][label] = security(path)
    runs = [performance(path) for path in sorted(RESULTS.glob(f'{label}-p*-performance.jtl'))]
    if runs:
        summary['performance'][label] = {'runs': runs, 'total_samples': sum(run['samples'] for run in runs),
            'total_failures': sum(run['failures'] for run in runs),
            'median': {key: statistics.median(run[key] for run in runs)
                for key in ['mean_ms', 'p50_ms', 'p95_ms', 'p99_ms', 'throughput_per_second']}}
if len(summary['security']) == 2:
    summary['security']['gain_percentage_points'] = summary['security']['after']['pass_percent'] - summary['security']['before']['pass_percent']
local = RESULTS / 'nginx-s1-security.jtl'
if local.exists():
    summary['additional_local_target'] = {'file': local.name, 'note': 'Despite the original label, localhost:5169 returned Kestrel/LISA; this is not Nginx evidence.'}
nginx = RESULTS / 'proxy-s1-security.jtl'
if nginx.exists():
    summary['nginx'] = security(nginx)
    nginx_rows = rows(nginx, 'SEC ')
    summary['nginx']['instance_ids'] = sorted({row.get('instance_id', '') for row in nginx_rows} - {''})
    summary['nginx']['rate_limit_sequence'] = [{key: row.get(key) for key in ['responseCode', 'expected_code', 'instance_id']}
        for row in nginx_rows if row['label'] == 'SEC Shared auth rate limit']
if len(summary['performance']) == 2:
    before = summary['performance']['before']
    after = summary['performance']['after']
    comparable = not before['total_failures'] and not after['total_failures']
    summary['performance']['comparison_valid'] = comparable
    if comparable:
        metrics = ['mean_ms', 'p50_ms', 'p95_ms', 'p99_ms']
        summary['performance']['improvement_percent'] = {key: (before['median'][key] - after['median'][key]) / before['median'][key] * 100
            if before['median'][key] else None for key in metrics}
        key = 'throughput_per_second'
        summary['performance']['improvement_percent'][key] = (after['median'][key] - before['median'][key]) / before['median'][key] * 100
RESULTS.joinpath('comparison-summary.json').write_text(json.dumps(summary, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
print(json.dumps({key: value for key, value in summary.items() if key in ['method', 'performance']}, indent=2))
for label in ['before', 'after']:
    value = summary['security'].get(label)
    if value: print(f"Security {label}: {value['passed']}/{value['samples']}; status={value['correct_status']}; headers={value['correct_headers']}; ProblemDetails={value['problem_schema_passed']}/{value['problem_schema_total']}")
if 'nginx' in summary:
    value = summary['nginx']
    print(f"Verified Nginx: {value['passed']}/{value['samples']}; instances={value['instance_ids']}")
