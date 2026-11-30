import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:payroll_app/core/api.dart';
import 'package:payroll_app/core/store.dart';
import 'package:payroll_app/main.dart';

import 'fake_server.dart';

void phone(WidgetTester tester) {
  tester.view.physicalSize = const Size(390, 844);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
}

void main() {
  testWidgets('signing in shows the employee their own pages', (tester) async {
    phone(tester);
    final server = FakeServer();
    await tester.pumpWidget(PayrollApp(session: Session(MemoryStore(), client: server.client)..starting = false));
    await tester.enterText(find.byKey(const Key('server')), 'payroll.example.test');
    await tester.enterText(find.byKey(const Key('identifier')), 'farai');
    await tester.enterText(find.byKey(const Key('password')), 'right');
    await tester.tap(find.widgetWithText(FilledButton, 'Sign in'));
    await tester.pumpAndSettle();

    expect(find.text('Hello, Farai'), findsOneWidget);
    expect(find.text('USD 569.53'), findsOneWidget);
    expect(find.text('Approvals'), findsNothing);
    await tester.tap(find.text('Payslips'));
    await tester.pumpAndSettle();
    expect(find.text('PS-202611-00002'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('a temporary password must be changed first', (tester) async {
    phone(tester);
    final server = FakeServer(mustChange: true);
    await tester.pumpWidget(PayrollApp(session: await server.signedIn()));
    await tester.pumpAndSettle();
    expect(find.text('Change password'), findsWidgets);
    expect(find.text('Hello, Farai'), findsNothing);
    expect(server.calls.where((c) => c.contains('self')), isEmpty);
  });

  testWidgets('a manager approves team leave after confirming', (tester) async {
    phone(tester);
    final server = FakeServer();
    await tester.pumpWidget(PayrollApp(session: await server.signedIn()));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Leave'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Approve'));
    await tester.pumpAndSettle();
    expect(server.calls, isNot(contains('POST self/team-leave/t1')));
    await tester.tap(find.widgetWithText(FilledButton, 'Approve').last);
    await tester.pumpAndSettle();
    final at = server.calls.indexOf('POST self/team-leave/t1');
    expect(at, greaterThan(0));
    expect(server.bodies[at], true);
  });

  testWidgets('an approver without self-service sees the runs waiting', (tester) async {
    phone(tester);
    final server = FakeServer(permissions: const ['payroll.view', 'payroll.approve']);
    await tester.pumpWidget(PayrollApp(session: await server.signedIn()));
    await tester.pumpAndSettle();
    expect(find.text('Monthly staff · 2026 / 11'), findsOneWidget);
    expect(find.text('Payslips'), findsNothing);
    expect(tester.takeException(), isNull);
  });

  testWidgets('signing out returns to the sign-in screen', (tester) async {
    phone(tester);
    final server = FakeServer();
    await tester.pumpWidget(PayrollApp(session: await server.signedIn()));
    await tester.pumpAndSettle();
    await tester.tap(find.byTooltip('My account'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Sign out'));
    await tester.pumpAndSettle();
    expect(find.byKey(const Key('identifier')), findsOneWidget);
    expect(find.text('Hello, Farai'), findsNothing);
  });
}
