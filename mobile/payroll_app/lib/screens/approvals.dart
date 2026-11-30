import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';

/// Payroll runs waiting for approval, for people with that right.
class ApprovalsScreen extends StatefulWidget {
  const ApprovalsScreen({super.key, required this.session});
  final Session session;

  @override
  State<ApprovalsScreen> createState() => _ApprovalsScreenState();
}

class _ApprovalsScreenState extends State<ApprovalsScreen> {
  int _version = 0;
  Session get session => widget.session;

  Future<List<Json>> _waiting() async {
    final year = DateTime.now().year;
    final runs = <Json>[];
    for (final y in [year - 1, year, year + 1]) {
      runs.addAll((await session.get('payroll-runs?year=$y') as List).cast<Json>());
    }
    return runs.where((r) => r['status'] == 'Submitted').toList();
  }

  @override
  Widget build(BuildContext context) => Loader<List<Json>>(
        key: ValueKey(_version),
        load: _waiting,
        builder: (context, runs, reload) => [
          const Heading('Payroll waiting for approval'),
          if (runs.isEmpty) const Empty(icon: Icons.task_alt, text: 'Nothing is waiting for you.'),
          for (final r in runs)
            Card(
              child: ListTile(
                contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
                leading: const CircleAvatar(child: Icon(Icons.payments)),
                title: Text('${r['payGroup']} · ${r['year']} / ${r['number']}', style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text('${r['employees']} employees · pay date ${day(r['payDate'] as String)}\n'
                    '${(r['totals'] as List).cast<Json>().map((t) => '${t['currency']} ${money(t['netPay'] as num)}').join(' · ')}'),
                trailing: const Icon(Icons.chevron_right),
                onTap: () async {
                  await Navigator.push(context, MaterialPageRoute(builder: (_) => RunScreen(session: session, id: r['id'] as String)));
                  if (mounted) setState(() => _version++);
                },
              ),
            ),
        ],
      );
}

class RunScreen extends StatefulWidget {
  const RunScreen({super.key, required this.session, required this.id});
  final Session session;
  final String id;

  @override
  State<RunScreen> createState() => _RunScreenState();
}

class _RunScreenState extends State<RunScreen> {
  bool _busy = false;

  Future<void> _act(String action, String question, String done) async {
    if (!await confirm(context, question, action == 'approve' ? 'Approve' : 'Send back') || !mounted) return;
    setState(() => _busy = true);
    final worked = await attempt(context, () => widget.session.post('payroll-runs/${widget.id}/$action'), done);
    if (!mounted) return;
    if (worked) {
      Navigator.pop(context);
    } else {
      setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Payroll run')),
        body: Loader<Json>(
          load: () async => await widget.session.get('payroll-runs/${widget.id}') as Json,
          builder: (context, data, reload) {
            final run = data['run'] as Json;
            final slips = (data['payslips'] as List).cast<Json>();
            final warnings = slips.where((s) => (s['warnings'] as int) > 0).length;
            final mine = data['canApproveSelf'] != true;
            return [
              HeroCard(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  Text('${run['payGroup']} · ${run['year']} / ${run['number']}', style: const TextStyle(fontSize: 20, fontWeight: FontWeight.w800)),
                  Text('${run['reference'] ?? ''}  ·  pay date ${day(run['payDate'] as String)}', style: const TextStyle(color: Colors.white70)),
                  const SizedBox(height: 12),
                  for (final t in (run['totals'] as List).cast<Json>()) ...[
                    Text('${t['currency']} ${money(t['netPay'] as num)}', style: const TextStyle(fontSize: 30, fontWeight: FontWeight.w800)),
                    Text('Gross ${money(t['earnings'] as num)} · deductions ${money(t['deductions'] as num)} · employer ${money(t['employerCost'] as num)}',
                        style: const TextStyle(color: Colors.white70)),
                  ],
                ]),
              ),
              Card(
                child: Column(children: [
                  ListTile(leading: const Icon(Icons.group), title: Text('${slips.length} payslips'), subtitle: Text(warnings == 0 ? 'No warnings' : '$warnings with warnings')),
                  ListTile(leading: const Icon(Icons.person), title: Text('Calculated by ${data['calculatedBy'] ?? '-'}'), subtitle: Text('Submitted by ${data['submittedBy'] ?? '-'}')),
                  if (data['rulesApproved'] != true) const ListTile(leading: Icon(Icons.warning_amber), title: Text('The tax rules used are not approved.')),
                ]),
              ),
              if (run['status'] == 'Submitted') ...[
                if (mine) const Padding(padding: EdgeInsets.all(8), child: Text('Someone else must approve a run you calculated or submitted.')),
                Row(children: [
                  Expanded(child: OutlinedButton(onPressed: _busy ? null : () => _act('return', 'Send this run back for changes?', 'Sent back.'), child: const Text('Send back'))),
                  const SizedBox(width: 12),
                  Expanded(child: FilledButton(onPressed: _busy || mine ? null : () => _act('approve', 'Approve this payroll? Payment files and payslips become available.', 'Payroll approved.'), child: const Text('Approve'))),
                ]),
              ],
              const Heading('Net pay by employee'),
              for (final s in slips)
                Card(
                  child: ListTile(
                    dense: true,
                    title: Text(s['employeeName'] as String),
                    subtitle: Text('${s['employeeNumber']}${(s['warnings'] as int) > 0 ? ' · ${s['warnings']} warning(s)' : ''}'),
                    trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                      for (final t in (s['totals'] as List).cast<Json>()) Text('${t['currency']} ${money(t['netPay'] as num)}', style: const TextStyle(fontWeight: FontWeight.w700)),
                    ]),
                  ),
                ),
            ];
          },
        ),
      );
}
