import 'package:flutter/material.dart';

import '../core/api.dart';
import '../core/files_stub.dart' if (dart.library.io) '../core/files_io.dart' as files;
import '../widgets/common.dart';

class PayslipsScreen extends StatelessWidget {
  const PayslipsScreen({super.key, required this.session});
  final Session session;

  @override
  Widget build(BuildContext context) => Loader<List<Json>>(
        load: () async => (await session.get('self/payslips') as List).cast<Json>(),
        builder: (context, slips, reload) => [
          if (slips.isEmpty) const Empty(icon: Icons.receipt_long_outlined, text: 'No payslips yet.'),
          for (final p in slips)
            Card(
              child: ListTile(
                contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
                leading: const CircleAvatar(child: Icon(Icons.receipt_long)),
                title: Text('${day(p['payDate'] as String)} pay', style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text((p['reference'] as String?) ?? 'Period ${p['year']} / ${p['number']}'),
                trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                  for (final t in (p['totals'] as List).cast<Json>()) Text('${t['currency']} ${money(t['netPay'] as num)}', style: const TextStyle(fontWeight: FontWeight.w800)),
                ]),
                onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => PayslipScreen(session: session, id: p['id'] as String))),
              ),
            ),
        ],
      );
}

class PayslipScreen extends StatefulWidget {
  const PayslipScreen({super.key, required this.session, required this.id});
  final Session session;
  final String id;

  @override
  State<PayslipScreen> createState() => _PayslipScreenState();
}

class _PayslipScreenState extends State<PayslipScreen> {
  bool _busy = false;

  Future<void> _pdf() async {
    setState(() => _busy = true);
    try {
      final bytes = await widget.session.bytes('self/payslips/${widget.id}/pdf');
      final problem = await files.open('payslip-${widget.id}.pdf', bytes);
      if (problem != null && mounted) say(context, problem);
    } on ApiException catch (e) {
      if (mounted) say(context, e.message);
    } catch (_) {
      if (mounted) say(context, 'The PDF could not be saved on this phone.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Payslip')),
        floatingActionButton: FloatingActionButton.extended(onPressed: _busy ? null : _pdf, icon: const Icon(Icons.picture_as_pdf), label: Text(_busy ? 'Getting…' : 'PDF')),
        body: Loader<Json>(
          load: () async => await widget.session.get('self/payslips/${widget.id}') as Json,
          builder: (context, slip, reload) {
            final lines = (slip['lines'] as List).cast<Json>();
            return [
              for (final total in (slip['totals'] as List).cast<Json>()) ...[
                HeroCard(
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text('Net pay ${slip['number'] != null ? '· ${slip['number']}' : ''}', style: const TextStyle(color: Colors.white70)),
                    Text('${total['currency']} ${money(total['netPay'] as num)}', style: const TextStyle(fontSize: 34, fontWeight: FontWeight.w800)),
                  ]),
                ),
                Card(
                  child: Column(children: [
                    for (final l in lines.where((l) => l['currency'] == total['currency']))
                      ListTile(
                        dense: true,
                        title: Text(l['name'] as String),
                        subtitle: l['type'] == 'Benefit' ? const Text('Benefit: taxed, not paid out') : null,
                        trailing: Text('${l['type'] == 'Deduction' ? '− ' : ''}${money(l['amount'] as num)}',
                            style: TextStyle(fontWeight: FontWeight.w700, color: l['type'] == 'Deduction' ? Theme.of(context).colorScheme.error : null)),
                      ),
                  ]),
                ),
              ],
            ];
          },
        ),
      );
}
