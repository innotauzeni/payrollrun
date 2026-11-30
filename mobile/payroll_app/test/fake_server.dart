import 'dart:convert';

import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:payroll_app/core/api.dart';
import 'package:payroll_app/core/store.dart';

/// Answers like the payroll API, and records what it was asked.
class FakeServer {
  FakeServer({this.permissions = const ['self.service'], this.mustChange = false});

  final List<String> permissions;
  final bool mustChange;
  final List<String> calls = [];
  final List<Object?> bodies = [];
  int refreshes = 0;
  /// The access token the server currently accepts.
  String accepted = 'access-1';
  bool refreshAllowed = true;

  Json auth(int n) => {
        'accessToken': 'access-$n',
        'refreshToken': 'refresh-$n',
        'user': {
          'id': 'u1', 'name': 'Farai', 'surname': 'Moyo', 'email': 'farai@alpha.test', 'clientId': 'c1', 'clientName': 'Alpha Mining',
          'permissions': permissions, 'mustChangePassword': mustChange, 'roles': ['Employee'],
        },
      };

  static const totals = [
    {'currency': 'USD', 'earnings': 750, 'deductions': 180.47, 'netPay': 569.53, 'employerCost': 42.75}
  ];

  late final client = MockClient((request) async {
    final path = '${request.url.path.replaceFirst('/api/v1/', '')}${request.url.hasQuery ? '?${request.url.query}' : ''}';
    calls.add('${request.method} $path');
    bodies.add(request.body.isEmpty ? null : jsonDecode(request.body));
    http.Response json(Object? body, [int status = 200]) =>
        http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json'});

    if (path == 'auth/login') {
      return (jsonDecode(request.body) as Map)['password'] == 'right' ? json(auth(1)) : json({'title': 'The sign-in name or password is not correct.'}, 401);
    }
    if (path == 'auth/refresh') {
      refreshes++;
      if (!refreshAllowed) return json({'title': 'Sign in again.'}, 401);
      accepted = 'access-${refreshes + 1}';
      return json(auth(refreshes + 1));
    }
    if (path == 'auth/logout') return http.Response('', 204);
    if (request.headers['Authorization'] != 'Bearer $accepted') return http.Response('', 401);
    return switch (path.split('?').first) {
      'self' => json({
          'name': 'Farai Moyo',
          'latestPayslip': {'id': 'p1', 'year': 2026, 'number': 11, 'payDate': '2026-11-30', 'totals': totals},
          'leave': [
            {'leaveType': 'Annual leave', 'taken': 3, 'pending': 0, 'balance': 19}
          ],
          'loans': [
            {'name': 'School fees', 'currency': 'USD', 'balance': 200, 'totalToRepay': 300}
          ],
          'pendingRequests': 1,
          'teamLeaveWaiting': 1,
        }),
      'self/payslips' => json([
          {'id': 'p1', 'year': 2026, 'number': 11, 'reference': 'PS-202611-00002', 'payDate': '2026-11-30', 'totals': totals}
        ]),
      'self/leave' => json({
          'team': [
            {'id': 't1', 'employeeName': 'Dube, Rudo', 'leaveType': 'Annual leave', 'startDate': '2026-12-07', 'endDate': '2026-12-09', 'days': 3, 'note': 'Family visit', 'status': 'Pending'}
          ],
          'mine': [
            {'id': 'l1', 'number': 'LV-2026-00001', 'leaveType': 'Annual leave', 'startDate': '2026-11-02', 'endDate': '2026-11-04', 'days': 3, 'status': 'Approved'}
          ],
        }),
      'self/options' => json({
          'leaveTypes': [
            {'id': 'a', 'name': 'Annual leave', 'isPaid': true}
          ],
          'banks': [
            {'id': 'b', 'name': 'CBZ Bank'}
          ],
          'currencies': ['USD'],
        }),
      'self/team-leave/t1' => json({'team': [], 'mine': []}),
      'payroll-runs' => json(path.endsWith('2026')
          ? [
              {'id': 'r1', 'payGroup': 'Monthly staff', 'year': 2026, 'number': 11, 'payDate': '2026-11-30', 'status': 'Submitted', 'employees': 8, 'totals': totals}
            ]
          : []),
      _ => json({'title': 'Not found.'}, 404),
    };
  });

  Future<Session> signedIn([Store? store]) async {
    final session = Session(store ?? MemoryStore(), client: client)..starting = false;
    await session.signIn('payroll.example.test', 'farai@alpha.test', 'right');
    return session;
  }
}
