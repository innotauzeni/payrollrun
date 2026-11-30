import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';

const requestKinds = {
  'Loan': ('Loan', Icons.account_balance_wallet_outlined),
  'Overtime': ('Overtime', Icons.schedule),
  'PersonalDetails': ('Personal details', Icons.badge_outlined),
  'BankAccount': ('Payment details', Icons.account_balance_outlined),
};

/// Only what belongs to the kind of request is sent; empty text is left out.
Json requestDetails(String kind, Map<String, String> text, {required DateTime date, required String? currency, required String method, required String? bankId}) {
  String? value(String key) => (text[key] ?? '').trim().isEmpty ? null : text[key]!.trim();
  num? number(String key) => num.tryParse((text[key] ?? '').trim());
  return switch (kind) {
    'Loan' => {'amount': number('amount'), 'months': number('months')?.toInt(), 'currency': currency, 'reason': value('reason')},
    'Overtime' => {'date': isoDate(date), 'hours': number('hours'), 'reason': value('reason')},
    'PersonalDetails' => {'phone': value('phone'), 'email': value('email'), 'address': value('address')},
    _ => {
        'method': method,
        'currency': currency,
        if (method == 'Bank') 'bankId': bankId,
        if (method == 'Bank') 'branchCode': value('branchCode'),
        if (method != 'Cash') 'accountNumber': value('accountNumber'),
        if (method != 'Cash') 'accountName': value('accountName'),
      },
  };
}

class RequestsScreen extends StatefulWidget {
  const RequestsScreen({super.key, required this.session});
  final Session session;

  @override
  State<RequestsScreen> createState() => _RequestsScreenState();
}

class _RequestsScreenState extends State<RequestsScreen> {
  int _version = 0;
  Session get session => widget.session;

  Future<void> _new() async {
    final Json options;
    try {
      options = await session.get('self/options') as Json;
    } on ApiException catch (e) {
      if (mounted) say(context, e.message);
      return;
    }
    if (!mounted) return;
    final currencies = (options['currencies'] as List).cast<String>();
    final banks = (options['banks'] as List).cast<Json>();
    var kind = 'Loan';
    var currency = currencies.isEmpty ? null : currencies.first;
    var method = 'Bank';
    var bankId = banks.isEmpty ? null : banks.first['id'] as String;
    var date = DateTime.now();
    final text = <String, TextEditingController>{};
    Widget input(String key, String label, {bool needed = true, bool number = false, int lines = 1}) => TextFormField(
          key: ValueKey('$kind-$key'),
          controller: text.putIfAbsent(key, TextEditingController.new),
          decoration: InputDecoration(labelText: label),
          keyboardType: number ? const TextInputType.numberWithOptions(decimal: true) : null,
          maxLines: lines,
          validator: needed ? (v) => number && num.tryParse((v ?? '').trim()) == null ? 'Enter a number' : mustFill(v) : null,
        );
    Widget choice(String label, String? value, Map<String, String> items, ValueChanged<String> pick) => DropdownButtonFormField<String>(
          initialValue: value,
          decoration: InputDecoration(labelText: label),
          items: [for (final e in items.entries) DropdownMenuItem(value: e.key, child: Text(e.value))],
          onChanged: (v) => pick(v!),
        );

    final sent = await SheetForm.show(
      context,
      SheetForm(
        title: 'New request',
        submit: () async => session.post('self/requests', {
          'kind': kind,
          'details': requestDetails(kind, {for (final e in text.entries) e.key: e.value.text}, date: date, currency: currency, method: method, bankId: bankId),
        }),
        fields: (context, changed) => [
          choice('What do you need?', kind, {for (final e in requestKinds.entries) e.key: e.value.$1}, (v) {
            kind = v;
            changed();
          }),
          if (kind == 'Loan') ...[input('amount', 'Amount', number: true), input('months', 'Months to repay', number: true)],
          if (kind == 'Overtime') ...[
            DateField(label: 'Day worked', value: date, onPicked: (d) {
              date = d;
              changed();
            }),
            input('hours', 'Hours', number: true),
          ],
          if (kind == 'BankAccount')
            choice('Paid by', method, const {'Bank': 'Bank', 'MobileWallet': 'Mobile wallet', 'Cash': 'Cash'}, (v) {
              method = v;
              changed();
            }),
          if (kind == 'Loan' || kind == 'BankAccount') choice('Currency', currency, {for (final c in currencies) c: c}, (v) => currency = v),
          if (kind == 'BankAccount' && method == 'Bank') ...[
            choice('Bank', bankId, {for (final b in banks) b['id'] as String: b['name'] as String}, (v) => bankId = v),
            input('branchCode', 'Branch code', needed: false),
          ],
          if (kind == 'BankAccount' && method != 'Cash') ...[input('accountNumber', 'Account or wallet number'), input('accountName', 'Account name', needed: false)],
          if (kind == 'PersonalDetails') ...[
            const Text('Fill in only what should change.'),
            input('phone', 'New phone', needed: false),
            input('email', 'New email', needed: false),
            input('address', 'New address', needed: false, lines: 2),
          ],
          if (kind == 'Loan' || kind == 'Overtime') input('reason', 'Reason or work done', lines: 2),
        ],
      ),
    );
    if (sent && mounted) {
      say(context, 'Request sent. Nothing changes until it is approved.');
      setState(() => _version++);
    }
  }

  Future<void> _open(Json r) async {
    final withdraw = await showModalBottomSheet<bool>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (context) => SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.fromLTRB(8, 0, 8, 16),
          child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            ListTile(title: Text(r['summary'] as String, style: const TextStyle(fontWeight: FontWeight.w800)), trailing: StatusChip(r['status'] as String)),
            for (final line in (r['lines'] as List)) ListTile(dense: true, title: Text('${line[0]}'), subtitle: Text('${line[1]}')),
            if (r['decisionNote'] != null) ListTile(dense: true, title: const Text('Reply'), subtitle: Text(r['decisionNote'] as String)),
            if (r['status'] == 'Pending')
              Padding(padding: const EdgeInsets.all(12), child: OutlinedButton(onPressed: () => Navigator.pop(context, true), child: const Text('Withdraw request'))),
          ]),
        ),
      ),
    );
    if (withdraw != true || !mounted) return;
    if (await attempt(context, () => session.post('self/requests/${r['id']}/cancel'), 'Withdrawn.') && mounted) setState(() => _version++);
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        backgroundColor: Colors.transparent,
        floatingActionButton: FloatingActionButton.extended(heroTag: 'request', onPressed: _new, icon: const Icon(Icons.add), label: const Text('New')),
        body: Loader<List<Json>>(
          key: ValueKey(_version),
          load: () async => (await session.get('self/requests') as List).cast<Json>(),
          builder: (context, requests, reload) => [
            if (requests.isEmpty) const Empty(icon: Icons.mail_outline, text: 'Ask for a loan, overtime pay or a change to your details.'),
            for (final r in requests)
              Card(
                child: ListTile(
                  leading: CircleAvatar(child: Icon(requestKinds[r['kind']]?.$2 ?? Icons.mail_outline)),
                  title: Text(requestKinds[r['kind']]?.$1 ?? r['kind'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                  subtitle: Text(r['summary'] as String),
                  trailing: StatusChip(r['status'] as String),
                  onTap: () => _open(r),
                ),
              ),
          ],
        ),
      );
}
