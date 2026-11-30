import 'package:flutter/material.dart';

import '../core/api.dart';
import '../widgets/common.dart';
import 'approvals.dart';
import 'leave.dart';
import 'overview.dart';
import 'payslips.dart';
import 'requests.dart';
import 'sign_in.dart';

/// The tabs follow what the person is allowed to do.
class HomeScreen extends StatefulWidget {
  const HomeScreen({super.key, required this.session});
  final Session session;

  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  int _index = 0;
  Session get session => widget.session;

  List<(String, IconData, IconData, Widget)> _tabs() => [
        if (session.can('self.service')) ...[
          ('Home', Icons.home_outlined, Icons.home, OverviewScreen(session: session, goTo: _goTo)),
          ('Payslips', Icons.receipt_long_outlined, Icons.receipt_long, PayslipsScreen(session: session)),
          ('Leave', Icons.beach_access_outlined, Icons.beach_access, LeaveScreen(session: session)),
          ('Requests', Icons.mail_outline, Icons.mail, RequestsScreen(session: session)),
        ],
        // an operator has no company of their own to approve for
        if (session.can('payroll.approve') && session.user?['clientId'] != null)
          ('Approvals', Icons.task_alt_outlined, Icons.task_alt, ApprovalsScreen(session: session)),
      ];

  void _goTo(String label) {
    final at = _tabs().indexWhere((t) => t.$1 == label);
    if (at >= 0) setState(() => _index = at);
  }

  @override
  Widget build(BuildContext context) {
    final tabs = _tabs();
    final index = tabs.isEmpty ? 0 : _index.clamp(0, tabs.length - 1);
    return Scaffold(
      appBar: AppBar(
        title: Text(tabs.isEmpty ? 'Payroll' : tabs[index].$1, style: const TextStyle(fontWeight: FontWeight.w800)),
        actions: [
          IconButton(
            tooltip: 'My account',
            onPressed: () => Navigator.push(context, MaterialPageRoute(builder: (_) => ProfileScreen(session: session))),
            icon: CircleAvatar(radius: 16, backgroundColor: brand, foregroundColor: Colors.white, child: Text(_initials(), style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w800))),
          ),
          const SizedBox(width: 8),
        ],
      ),
      body: tabs.isEmpty
          ? const Padding(padding: EdgeInsets.all(24), child: Empty(icon: Icons.desktop_windows_outlined, text: 'There is nothing for this account in the phone app. Use the web console.'))
          : tabs[index].$4,
      bottomNavigationBar: tabs.length < 2
          ? null
          : NavigationBar(
              selectedIndex: index,
              onDestinationSelected: (i) => setState(() => _index = i),
              destinations: [for (final t in tabs) NavigationDestination(icon: Icon(t.$2), selectedIcon: Icon(t.$3), label: t.$1)],
            ),
    );
  }

  String _initials() => session.name.split(' ').where((w) => w.isNotEmpty).take(2).map((w) => w[0].toUpperCase()).join();
}

class ProfileScreen extends StatelessWidget {
  const ProfileScreen({super.key, required this.session});
  final Session session;

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('My account')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          HeroCard(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(session.name, style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w800)),
              Text('${session.user?['email'] ?? ''}', style: const TextStyle(color: Colors.white70)),
              Text('${session.user?['clientName'] ?? 'Platform operator'}', style: const TextStyle(color: Colors.white70)),
            ]),
          ),
          Card(
            child: Column(children: [
              ListTile(leading: const Icon(Icons.dns_outlined), title: const Text('Server'), subtitle: Text(session.server)),
              ListTile(
                leading: const Icon(Icons.key_outlined),
                title: const Text('Change password'),
                trailing: const Icon(Icons.chevron_right),
                onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => ChangePasswordScreen(session: session))),
              ),
              ListTile(
                leading: Icon(Icons.logout, color: Theme.of(context).colorScheme.error),
                title: Text('Sign out', style: TextStyle(color: Theme.of(context).colorScheme.error)),
                onTap: () async {
                  Navigator.popUntil(context, (route) => route.isFirst);
                  await session.signOut();
                },
              ),
            ]),
          ),
        ]),
      );
}
