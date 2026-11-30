import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';

class OverviewScreen extends StatelessWidget {
  const OverviewScreen({super.key, required this.session, required this.goTo});
  final Session session;
  /// Moves to another tab by its label.
  final ValueChanged<String> goTo;

  @override
  Widget build(BuildContext context) => Loader<Json>(
        load: () async => await session.get('self') as Json,
        builder: (context, data, reload) {
          final slip = data['latestPayslip'] as Json?;
          final leave = (data['leave'] as List).cast<Json>();
          final loans = (data['loans'] as List).cast<Json>();
          final waiting = data['teamLeaveWaiting'] as int;
          final text = Theme.of(context).textTheme;
          return [
            HeroCard(
              onTap: () => goTo('Payslips'),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text('Hello, ${session.user?['name'] ?? ''}', style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w800)),
                const SizedBox(height: 16),
                if (slip == null) const Text('No payslips yet. They appear once payroll is released.')
                else ...[
                  Text('Latest net pay · ${day(slip['payDate'] as String)}', style: const TextStyle(color: Colors.white70)),
                  for (final t in (slip['totals'] as List).cast<Json>())
                    Text('${t['currency']} ${money(t['netPay'] as num)}', style: const TextStyle(fontSize: 34, fontWeight: FontWeight.w800)),
                ],
              ]),
            ),
            if (waiting > 0)
              Card(
                color: Theme.of(context).colorScheme.tertiaryContainer,
                child: ListTile(
                  leading: const Icon(Icons.how_to_reg),
                  title: Text('$waiting leave request(s) from your team'),
                  trailing: const Icon(Icons.chevron_right),
                  onTap: () => goTo('Leave'),
                ),
              ),
            const Heading('Leave balances'),
            if (leave.isEmpty) const Empty(icon: Icons.beach_access_outlined, text: 'No leave types are set up.'),
            for (final l in leave)
              Card(
                child: ListTile(
                  leading: const CircleAvatar(child: Icon(Icons.beach_access)),
                  title: Text(l['leaveType'] as String),
                  subtitle: Text('Taken ${l['taken']}${(l['pending'] as num) > 0 ? ' · waiting ${l['pending']}' : ''}'),
                  trailing: Text('${l['balance']} days', style: text.titleMedium?.copyWith(fontWeight: FontWeight.w800)),
                ),
              ),
            if (loans.isNotEmpty) const Heading('Loans'),
            for (final loan in loans)
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(16),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Row(children: [
                      Expanded(child: Text(loan['name'] as String)),
                      Text('${loan['currency']} ${money(loan['balance'] as num)} left', style: const TextStyle(fontWeight: FontWeight.w700)),
                    ]),
                    const SizedBox(height: 10),
                    LinearProgressIndicator(
                      value: 1 - (loan['balance'] as num) / (loan['totalToRepay'] as num),
                      minHeight: 8,
                      borderRadius: BorderRadius.circular(8),
                    ),
                  ]),
                ),
              ),
          ];
        },
      );
}
