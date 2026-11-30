import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';

class SignInScreen extends StatefulWidget {
  const SignInScreen({super.key, required this.session});
  final Session session;

  @override
  State<SignInScreen> createState() => _SignInScreenState();
}

class _SignInScreenState extends State<SignInScreen> {
  final _form = GlobalKey<FormState>();
  late final _server = TextEditingController(text: widget.session.server);
  final _name = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  bool _reveal = false;
  String? _error;

  @override
  void dispose() {
    _server.dispose();
    _name.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_busy || !_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.session.signIn(_server.text, _name.text, _password.text);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        body: Container(
          decoration: const BoxDecoration(gradient: LinearGradient(colors: [Color(0xFF0F766E), brandDeep, Color(0xFF020617)], begin: Alignment.topLeft, end: Alignment.bottomRight)),
          child: SafeArea(
            child: Center(
              child: SingleChildScrollView(
                padding: const EdgeInsets.all(24),
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 420),
                  child: Column(children: [
                    Container(
                      width: 76,
                      height: 76,
                      decoration: BoxDecoration(color: Colors.white.withValues(alpha: 0.16), borderRadius: BorderRadius.circular(24)),
                      child: const Icon(Icons.payments_rounded, color: Colors.white, size: 40),
                    ),
                    const SizedBox(height: 20),
                    const Text('Payroll', style: TextStyle(color: Colors.white, fontSize: 32, fontWeight: FontWeight.w800)),
                    const SizedBox(height: 4),
                    const Text('Your pay, leave and approvals', style: TextStyle(color: Colors.white70)),
                    const SizedBox(height: 28),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(20),
                        child: Form(
                          key: _form,
                          child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                            if (_error != null) ErrorCard(message: _error!),
                            TextFormField(
                              key: const Key('server'),
                              controller: _server,
                              decoration: const InputDecoration(labelText: 'Server address', hintText: 'payroll.yourcompany.com', prefixIcon: Icon(Icons.dns_outlined)),
                              keyboardType: TextInputType.url,
                              autocorrect: false,
                              validator: mustFill,
                            ),
                            const SizedBox(height: 14),
                            TextFormField(
                              key: const Key('identifier'),
                              controller: _name,
                              decoration: const InputDecoration(labelText: 'Email or username', prefixIcon: Icon(Icons.person_outline)),
                              autocorrect: false,
                              textInputAction: TextInputAction.next,
                              autofillHints: const [AutofillHints.username],
                              validator: mustFill,
                            ),
                            const SizedBox(height: 14),
                            TextFormField(
                              key: const Key('password'),
                              controller: _password,
                              obscureText: !_reveal,
                              decoration: InputDecoration(
                                labelText: 'Password',
                                prefixIcon: const Icon(Icons.lock_outline),
                                suffixIcon: IconButton(
                                  tooltip: _reveal ? 'Hide password' : 'Show password',
                                  icon: Icon(_reveal ? Icons.visibility_off : Icons.visibility),
                                  onPressed: () => setState(() => _reveal = !_reveal),
                                ),
                              ),
                              autofillHints: const [AutofillHints.password],
                              onFieldSubmitted: (_) => _submit(),
                              validator: mustFill,
                            ),
                            const SizedBox(height: 20),
                            FilledButton(onPressed: _busy ? null : _submit, child: Text(_busy ? 'Signing in…' : 'Sign in')),
                          ]),
                        ),
                      ),
                    ),
                  ]),
                ),
              ),
            ),
          ),
        ),
      );
}

/// Shown while the password is a temporary one, and from the profile screen.
class ChangePasswordScreen extends StatefulWidget {
  const ChangePasswordScreen({super.key, required this.session, this.forced = false});
  final Session session;
  final bool forced;

  @override
  State<ChangePasswordScreen> createState() => _ChangePasswordScreenState();
}

class _ChangePasswordScreenState extends State<ChangePasswordScreen> {
  final _form = GlobalKey<FormState>();
  final _current = TextEditingController();
  final _next = TextEditingController();
  final _again = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _current.dispose();
    _next.dispose();
    _again.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_busy || !_form.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await widget.session.changePassword(_current.text, _next.text);
      if (mounted && !widget.forced) {
        say(context, 'Password changed.');
        Navigator.pop(context);
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _field(TextEditingController controller, String label, [String? Function(String?)? validator]) => Padding(
        padding: const EdgeInsets.only(bottom: 14),
        child: TextFormField(controller: controller, obscureText: true, decoration: InputDecoration(labelText: label), validator: validator ?? mustFill),
      );

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(
          title: const Text('Change password'),
          actions: [if (widget.forced) TextButton(onPressed: widget.session.signOut, child: const Text('Sign out'))],
        ),
        body: Form(
          key: _form,
          child: ListView(padding: const EdgeInsets.all(20), children: [
            if (widget.forced) const Padding(padding: EdgeInsets.only(bottom: 16), child: Text('Your password is temporary. Choose your own to continue.')),
            if (_error != null) ErrorCard(message: _error!),
            _field(_current, 'Current password'),
            _field(_next, 'New password'),
            _field(_again, 'New password again', (v) => v == _next.text ? mustFill(v) : 'The two passwords differ'),
            const Text('At least 10 characters, with upper and lower case letters, a digit and a symbol.'),
            const SizedBox(height: 20),
            FilledButton(onPressed: _busy ? null : _submit, child: const Text('Change password')),
          ]),
        ),
      );
}
