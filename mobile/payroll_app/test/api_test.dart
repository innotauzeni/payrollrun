import 'package:flutter_test/flutter_test.dart';
import 'package:payroll_app/core/api.dart';
import 'package:payroll_app/core/store.dart';
import 'package:payroll_app/screens/requests.dart';

import 'fake_server.dart';

void main() {
  test('a password only crosses the internet encrypted', () {
    expect(cleanServer('payroll.example.com/'), 'https://payroll.example.com');
    expect(cleanServer(' http://10.0.2.2:5230 '), 'http://10.0.2.2:5230');
    expect(cleanServer('http://192.168.1.20:5230/'), 'http://192.168.1.20:5230');
    expect(cleanServer('http://localhost:5230'), 'http://localhost:5230');
    for (final bad in ['http://payroll.example.com', 'http://172.32.0.1', 'http://10.evil.com', 'ftp://host', '']) {
      expect(() => cleanServer(bad), throwsA(isA<ApiException>()), reason: bad);
    }
  });

  test('a wrong password is explained and nothing is kept', () async {
    final server = FakeServer();
    final store = MemoryStore();
    final session = Session(store, client: server.client);
    await expectLater(session.signIn('payroll.example.test', 'farai', 'wrong'), throwsA(predicate((e) => '$e'.contains('not correct'))));
    expect(session.signedIn, isFalse);
    expect(store.values['refresh'], isNull);
  });

  test('expired access is renewed once, however many requests were waiting', () async {
    final server = FakeServer();
    final store = MemoryStore();
    final session = await server.signedIn(store);
    server.accepted = 'something newer';
    await Future.wait([session.get('self'), session.get('self/payslips'), session.get('self/leave')]);
    expect(server.refreshes, 1);
    expect(store.values['refresh'], 'refresh-2');
  });

  test('a rejected renewal signs the person out', () async {
    final server = FakeServer();
    final store = MemoryStore();
    final session = await server.signedIn(store);
    server
      ..accepted = 'gone'
      ..refreshAllowed = false;
    await expectLater(session.get('self'), throwsA(isA<ApiException>()));
    expect(session.signedIn, isFalse);
    expect(store.values['refresh'], isNull);
  });

  test('a saved sign-in is picked up when the app starts', () async {
    final server = FakeServer();
    final store = MemoryStore();
    await server.signedIn(store);
    final again = Session(store, client: server.client);
    await again.start();
    expect(again.signedIn, isTrue);
    await again.signOut();
    expect(store.values['refresh'], isNull);
    expect(store.values['server'], 'https://payroll.example.test');
  });

  test('a request sends only what belongs to its kind', () {
    final text = {'amount': '300', 'months': '3', 'reason': ' School fees ', 'phone': '077', 'accountNumber': '123', 'hours': '5'};
    final day = DateTime(2026, 11, 28);
    expect(requestDetails('Loan', text, date: day, currency: 'USD', method: 'Bank', bankId: 'b'), {'amount': 300, 'months': 3, 'currency': 'USD', 'reason': 'School fees'});
    expect(requestDetails('Overtime', text, date: day, currency: 'USD', method: 'Bank', bankId: 'b'), {'date': '2026-11-28', 'hours': 5, 'reason': 'School fees'});
    expect(requestDetails('BankAccount', text, date: day, currency: 'USD', method: 'Cash', bankId: 'b'), {'method': 'Cash', 'currency': 'USD'});
  });
}
