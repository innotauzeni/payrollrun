import 'package:flutter/material.dart';

import 'core/api.dart';
import 'core/store.dart';
import 'screens/home.dart';
import 'screens/sign_in.dart';
import 'widgets/common.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(PayrollApp(session: Session(DeviceStore())..start()));
}

ThemeData theme(Brightness brightness) {
  final scheme = ColorScheme.fromSeed(seedColor: brand, brightness: brightness);
  final dark = brightness == Brightness.dark;
  return ThemeData(
    colorScheme: scheme,
    scaffoldBackgroundColor: dark ? const Color(0xFF0B1220) : const Color(0xFFF4F7F9),
    appBarTheme: const AppBarTheme(centerTitle: false, scrolledUnderElevation: 0, backgroundColor: Colors.transparent),
    cardTheme: CardThemeData(
      elevation: 0,
      margin: const EdgeInsets.symmetric(vertical: 5),
      color: dark ? const Color(0xFF131C2E) : Colors.white,
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(20), side: BorderSide(color: dark ? const Color(0xFF1F2A40) : const Color(0xFFE6ECF0))),
    ),
    inputDecorationTheme: InputDecorationTheme(border: OutlineInputBorder(borderRadius: BorderRadius.circular(14))),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(minimumSize: const Size(64, 50), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14))),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(minimumSize: const Size(64, 50), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14))),
    ),
  );
}

class PayrollApp extends StatefulWidget {
  const PayrollApp({super.key, required this.session});
  final Session session;

  @override
  State<PayrollApp> createState() => _PayrollAppState();
}

class _PayrollAppState extends State<PayrollApp> {
  final _navigator = GlobalKey<NavigatorState>();
  bool _wasSignedIn = false;

  @override
  void initState() {
    super.initState();
    widget.session.addListener(_changed);
  }

  /// When a sign-in ends, no screen of the person who left stays open.
  void _changed() {
    if (_wasSignedIn && !widget.session.signedIn) _navigator.currentState?.popUntil((route) => route.isFirst);
    _wasSignedIn = widget.session.signedIn;
  }

  @override
  void dispose() {
    widget.session.removeListener(_changed);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => MaterialApp(
        title: 'Payroll',
        debugShowCheckedModeBanner: false,
        navigatorKey: _navigator,
        theme: theme(Brightness.light),
        darkTheme: theme(Brightness.dark),
        home: ListenableBuilder(
          listenable: widget.session,
          builder: (context, _) {
            final session = widget.session;
            if (session.starting) return const Scaffold(body: Center(child: CircularProgressIndicator()));
            if (session.startError != null) {
              return Scaffold(
                body: SafeArea(
                  child: Padding(
                    padding: const EdgeInsets.all(24),
                    child: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                      ErrorCard(message: session.startError!, onRetry: session.start),
                      TextButton(onPressed: () async {
                        await session.signOut();
                        await session.start();
                      }, child: const Text('Sign out')),
                    ]),
                  ),
                ),
              );
            }
            if (!session.signedIn) return SignInScreen(session: session);
            if (session.mustChangePassword) return ChangePasswordScreen(session: session, forced: true);
            return HomeScreen(key: ValueKey(session.user?['id']), session: session);
          },
        ),
      );
}
