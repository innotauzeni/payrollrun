import 'package:flutter/material.dart';
import 'package:intl/intl.dart';

import '../core/api.dart';

final _money = NumberFormat('#,##0.00', 'en_US');
String money(num? value) => _money.format(value ?? 0);
String day(String? iso) => iso == null ? '' : DateFormat('d MMM yyyy').format(DateTime.parse(iso));
String isoDate(DateTime d) => DateFormat('yyyy-MM-dd').format(d);

const brand = Color(0xFF0F766E);
const brandDeep = Color(0xFF042F2E);

/// Loads something, shows it, and offers pull-to-refresh and a retry.
class Loader<T> extends StatefulWidget {
  const Loader({super.key, required this.load, required this.builder});
  final Future<T> Function() load;
  /// The list's children; reload fetches again.
  final List<Widget> Function(BuildContext context, T data, Future<void> Function() reload) builder;

  @override
  State<Loader<T>> createState() => _LoaderState<T>();
}

class _LoaderState<T> extends State<Loader<T>> {
  T? _data;
  String? _error;

  @override
  void initState() {
    super.initState();
    _reload();
  }

  Future<void> _reload() async {
    try {
      final data = await widget.load();
      if (mounted) {
        setState(() {
          _data = data;
          _error = null;
        });
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    }
  }

  @override
  Widget build(BuildContext context) {
    final data = _data;
    if (data == null && _error == null) return const Center(child: CircularProgressIndicator());
    return RefreshIndicator(
      onRefresh: _reload,
      child: ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: const EdgeInsets.fromLTRB(16, 16, 16, 96),
        children: [
          if (_error != null) ErrorCard(message: _error!, onRetry: _reload),
          if (data != null) ...widget.builder(context, data, _reload),
        ],
      ),
    );
  }
}

class ErrorCard extends StatelessWidget {
  const ErrorCard({super.key, required this.message, this.onRetry});
  final String message;
  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Card(
      color: colors.errorContainer,
      child: ListTile(
        leading: Icon(Icons.error_outline, color: colors.onErrorContainer),
        title: Text(message, style: TextStyle(color: colors.onErrorContainer)),
        trailing: onRetry == null ? null : TextButton(onPressed: onRetry, child: const Text('Retry')),
      ),
    );
  }
}

class Empty extends StatelessWidget {
  const Empty({super.key, required this.icon, required this.text});
  final IconData icon;
  final String text;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 48),
        child: Column(children: [
          Icon(icon, size: 48, color: Theme.of(context).colorScheme.outline),
          const SizedBox(height: 12),
          Text(text, textAlign: TextAlign.center, style: Theme.of(context).textTheme.bodyMedium),
        ]),
      );
}

class Heading extends StatelessWidget {
  const Heading(this.text, {super.key});
  final String text;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(4, 16, 4, 8),
        child: Text(text, style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
      );
}

class StatusChip extends StatelessWidget {
  const StatusChip(this.status, {super.key});
  final String status;

  @override
  Widget build(BuildContext context) {
    final dark = Theme.of(context).brightness == Brightness.dark;
    final base = switch (status) {
      'Approved' || 'Closed' => Colors.green,
      'Pending' || 'Submitted' => Colors.amber,
      'Rejected' => Colors.red,
      _ => Colors.blueGrey,
    };
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(color: base.withValues(alpha: dark ? 0.25 : 0.15), borderRadius: BorderRadius.circular(99)),
      child: Text(status, style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: dark ? base.shade200 : base.shade900)),
    );
  }
}

/// The coloured panel that leads a screen.
class HeroCard extends StatelessWidget {
  const HeroCard({super.key, required this.child, this.onTap});
  final Widget child;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => Container(
        margin: const EdgeInsets.only(bottom: 8),
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(28),
          gradient: const LinearGradient(colors: [Color(0xFF0D9488), brandDeep], begin: Alignment.topLeft, end: Alignment.bottomRight),
          boxShadow: [BoxShadow(color: brand.withValues(alpha: 0.35), blurRadius: 24, offset: const Offset(0, 12))],
        ),
        child: Material(
          color: Colors.transparent,
          child: InkWell(
            borderRadius: BorderRadius.circular(28),
            onTap: onTap,
            child: Padding(
              padding: const EdgeInsets.all(24),
              child: DefaultTextStyle.merge(style: const TextStyle(color: Colors.white), child: SizedBox(width: double.infinity, child: child)),
            ),
          ),
        ),
      );
}

Future<bool> confirm(BuildContext context, String message, String action) async =>
    await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Please confirm'),
        content: Text(message),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(context, true), child: Text(action)),
        ],
      ),
    ) ??
    false;

void say(BuildContext context, String message) => ScaffoldMessenger.of(context)
  ..hideCurrentSnackBar()
  ..showSnackBar(SnackBar(content: Text(message), behavior: SnackBarBehavior.floating));

/// Runs an action and reports how it went. True when it worked.
Future<bool> attempt(BuildContext context, Future<void> Function() action, String done) async {
  try {
    await action();
    if (context.mounted) say(context, done);
    return true;
  } on ApiException catch (e) {
    if (context.mounted) say(context, e.message);
    return false;
  }
}

/// A form in a sheet that rises from the bottom. Submit returns when the server has accepted it.
class SheetForm extends StatefulWidget {
  const SheetForm({super.key, required this.title, required this.fields, required this.submit, this.action = 'Send'});
  final String title;
  final String action;
  final List<Widget> Function(BuildContext context, VoidCallback changed) fields;
  final Future<void> Function() submit;

  static Future<bool> show(BuildContext context, SheetForm form) async =>
      await showModalBottomSheet<bool>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true, builder: (_) => form) ?? false;

  @override
  State<SheetForm> createState() => _SheetFormState();
}

class _SheetFormState extends State<SheetForm> {
  final _form = GlobalKey<FormState>();
  String? _error;
  bool _busy = false;

  Future<void> _send() async {
    if (!_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.submit();
      if (mounted) Navigator.pop(context, true);
    } on ApiException catch (e) {
      if (mounted) {
        setState(() {
          _busy = false;
          _error = e.message;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => Padding(
        padding: EdgeInsets.fromLTRB(20, 0, 20, 20 + MediaQuery.viewInsetsOf(context).bottom),
        child: Form(
          key: _form,
          child: SingleChildScrollView(
            child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              Text(widget.title, style: Theme.of(context).textTheme.titleLarge?.copyWith(fontWeight: FontWeight.w800)),
              const SizedBox(height: 16),
              if (_error != null) ErrorCard(message: _error!),
              for (final field in widget.fields(context, () => setState(() {}))) Padding(padding: const EdgeInsets.only(bottom: 14), child: field),
              FilledButton(onPressed: _busy ? null : _send, child: Text(_busy ? 'Sending…' : widget.action)),
            ]),
          ),
        ),
      );
}

String? mustFill(String? value) => (value ?? '').trim().isEmpty ? 'Required' : null;

/// A date chosen from the calendar.
class DateField extends StatelessWidget {
  const DateField({super.key, required this.label, required this.value, required this.onPicked});
  final String label;
  final DateTime value;
  final ValueChanged<DateTime> onPicked;

  @override
  Widget build(BuildContext context) => InkWell(
        borderRadius: BorderRadius.circular(14),
        onTap: () async {
          final picked = await showDatePicker(context: context, initialDate: value, firstDate: DateTime(value.year - 2), lastDate: DateTime(value.year + 3));
          if (picked != null) onPicked(picked);
        },
        child: InputDecorator(
          decoration: InputDecoration(labelText: label, suffixIcon: const Icon(Icons.calendar_today)),
          child: Text(day(isoDate(value))),
        ),
      );
}
