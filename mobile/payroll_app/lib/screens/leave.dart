import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';

class LeaveScreen extends StatelessWidget {
  const LeaveScreen({super.key, required this.session});
  final Session session;

  @override
  Widget build(BuildContext context) {
    final key = GlobalKey<State>();
    return _LeaveList(key: key, session: session);
  }
}

class _LeaveList extends StatefulWidget {
  const _LeaveList({super.key, required this.session});
  final Session session;

  @override
  State<_LeaveList> createState() => _LeaveListState();
}

class _LeaveListState extends State<_LeaveList> {
  /// Changing it loads the list afresh.
  int _version = 0;

  Session get session => widget.session;
  void _again() => setState(() => _version++);

  Future<void> _apply() async {
    final Json options;
    try {
      options = await session.get('self/options') as Json;
    } on ApiException catch (e) {
      if (mounted) say(context, e.message);
      return;
    }
    if (!mounted) return;
    final types = (options['leaveTypes'] as List).cast<Json>();
    if (types.isEmpty) return say(context, 'No leave types are set up yet.');
    var type = types.first['id'] as String;
    var from = DateTime.now();
    var to = DateTime.now();
    final note = TextEditingController();
    final sent = await SheetForm.show(
      context,
      SheetForm(
        title: 'Apply for leave',
        submit: () async => session.post('self/leave', {'leaveTypeId': type, 'startDate': isoDate(from), 'endDate': isoDate(to), 'note': note.text.trim().isEmpty ? null : note.text.trim()}),
        fields: (context, changed) => [
          DropdownButtonFormField<String>(
            initialValue: type,
            decoration: const InputDecoration(labelText: 'Leave type'),
            items: [for (final t in types) DropdownMenuItem(value: t['id'] as String, child: Text('${t['name']}${t['isPaid'] == true ? '' : ' (unpaid)'}'))],
            onChanged: (v) => type = v!,
          ),
          DateField(label: 'First day', value: from, onPicked: (d) {
            from = d;
            if (to.isBefore(from)) to = from;
            changed();
          }),
          DateField(label: 'Last day', value: to, onPicked: (d) {
            to = d;
            changed();
          }),
          TextFormField(controller: note, maxLength: 300, decoration: const InputDecoration(labelText: 'Note for your manager')),
        ],
      ),
    );
    if (sent && mounted) {
      say(context, 'Leave request sent.');
      _again();
    }
  }

  Future<void> _act(String question, String action, Future<void> Function() call, String done) async {
    if (!await confirm(context, question, action) || !mounted) return;
    if (await attempt(context, call, done) && mounted) _again();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        backgroundColor: Colors.transparent,
        floatingActionButton: FloatingActionButton.extended(heroTag: 'leave', onPressed: _apply, icon: const Icon(Icons.add), label: const Text('Apply')),
        body: Loader<Json>(
          key: ValueKey(_version),
          load: () async => await session.get('self/leave') as Json,
          builder: (context, data, reload) {
            final team = (data['team'] as List).cast<Json>();
            final mine = (data['mine'] as List).cast<Json>();
            return [
              if (team.isNotEmpty) const Heading('Waiting for your approval'),
              for (final l in team)
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                      Text(l['employeeName'] as String, style: const TextStyle(fontWeight: FontWeight.w800, fontSize: 16)),
                      const SizedBox(height: 4),
                      Text('${l['leaveType']} · ${day(l['startDate'] as String)} to ${day(l['endDate'] as String)} · ${l['days']} day(s)'),
                      if (l['note'] != null) Text('"${l['note']}"', style: const TextStyle(fontStyle: FontStyle.italic)),
                      const SizedBox(height: 12),
                      Row(children: [
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () => _act('Reject this leave for ${l['employeeName']}?', 'Reject', () => session.post('self/team-leave/${l['id']}', false), 'Leave rejected.'),
                            child: const Text('Reject'),
                          ),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          child: FilledButton(
                            onPressed: () => _act('Approve ${l['days']} day(s) for ${l['employeeName']}?', 'Approve', () => session.post('self/team-leave/${l['id']}', true), 'Leave approved.'),
                            child: const Text('Approve'),
                          ),
                        ),
                      ]),
                    ]),
                  ),
                ),
              const Heading('My leave'),
              if (mine.isEmpty) const Empty(icon: Icons.beach_access_outlined, text: 'You have not applied for leave.'),
              for (final l in mine)
                Card(
                  child: ListTile(
                    title: Text('${l['leaveType']} · ${l['days']} day(s)', style: const TextStyle(fontWeight: FontWeight.w700)),
                    subtitle: Text('${day(l['startDate'] as String)} to ${day(l['endDate'] as String)}${l['number'] != null ? '\n${l['number']}' : ''}'),
                    trailing: StatusChip(l['status'] as String),
                    onTap: l['status'] != 'Pending'
                        ? null
                        : () => _act('Withdraw your ${l['leaveType']} from ${day(l['startDate'] as String)}?', 'Withdraw', () => session.post('self/leave/${l['id']}/cancel'), 'Withdrawn.'),
                  ),
                ),
            ];
          },
        ),
      );
}
