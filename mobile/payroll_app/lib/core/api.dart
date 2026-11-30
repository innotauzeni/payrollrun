import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;

import 'store.dart';

typedef Json = Map<String, dynamic>;

class ApiException implements Exception {
  ApiException(this.message, [this.status = 0]);
  final String message;
  final int status;
  @override
  String toString() => message;
}

/// Accepts a server address. Plain http is allowed only on this machine or a private network, so a password
/// never crosses the internet unencrypted.
String cleanServer(String input) {
  var text = input.trim();
  if (text.isEmpty) throw ApiException('Enter the server address.');
  if (!text.contains('://')) text = 'https://$text';
  final uri = Uri.tryParse(text);
  if (uri == null || uri.host.isEmpty || !(uri.isScheme('http') || uri.isScheme('https'))) {
    throw ApiException('That server address is not valid.');
  }
  if (uri.isScheme('http') && !_isLocal(uri.host)) {
    throw ApiException('Use https for this server. Plain http is only for a server on your own network.');
  }
  return uri.replace(path: uri.path.replaceAll(RegExp(r'/+$'), ''), query: null, fragment: null).toString().replaceAll(RegExp(r'[/?#]+$'), '');
}

bool _isLocal(String host) {
  if (host == 'localhost') return true;
  final parts = host.split('.').map(int.tryParse).toList();
  if (parts.length != 4 || parts.any((p) => p == null || p < 0 || p > 255)) return false;
  final a = parts[0]!, b = parts[1]!;
  return a == 127 || a == 10 || (a == 192 && b == 168) || (a == 172 && b >= 16 && b <= 31);
}

/// The signed-in person and the requests made as them.
class Session extends ChangeNotifier {
  Session(this._store, {http.Client? client}) : _http = client ?? http.Client();

  final Store _store;
  final http.Client _http;
  static const _timeout = Duration(seconds: 30);

  String server = '';
  String? _access;
  String? _refresh;
  Json? user;
  Future<void>? _refreshing;

  /// True until the saved sign-in has been looked at.
  bool starting = true;
  /// Set when a saved sign-in could not be checked because the server was not reached.
  String? startError;

  bool get signedIn => user != null && _access != null;
  bool get mustChangePassword => user?['mustChangePassword'] == true;
  bool can(String permission) => (user?['permissions'] as List?)?.contains(permission) ?? false;
  String get name => '${user?['name'] ?? ''} ${user?['surname'] ?? ''}'.trim();

  Future<void> start() async {
    starting = true;
    startError = null;
    notifyListeners();
    try {
      server = await _store.read('server') ?? '';
      _refresh = await _store.read('refresh');
      if (server.isNotEmpty && _refresh != null) await _renew();
    } on ApiException catch (e) {
      if (e.status != 401) startError = e.message;
    } catch (_) {
      // an unreadable store means signing in again
      await _forget();
    }
    starting = false;
    notifyListeners();
  }

  Future<void> signIn(String address, String identifier, String password) async {
    server = cleanServer(address);
    final result = await _send('POST', 'auth/login', body: {'identifier': identifier.trim(), 'password': password}, auth: false);
    await _store.write('server', server);
    await _accept(result as Json);
  }

  Future<void> changePassword(String current, String next) async {
    final result = await post('auth/change-password', {'currentPassword': current, 'newPassword': next});
    await _accept(result as Json);
  }

  Future<void> signOut() async {
    final token = _refresh;
    if (token != null) {
      try {
        await _send('POST', 'auth/logout', body: {'refreshToken': token}, auth: false);
      } on ApiException {
        // signing out of this phone must work without a network
      }
    }
    await _forget();
    notifyListeners();
  }

  Future<dynamic> get(String path) => _authorised(() => _send('GET', path));
  Future<dynamic> post(String path, [Object? body]) => _authorised(() => _send('POST', path, body: body ?? const <String, dynamic>{}));
  Future<Uint8List> bytes(String path) async => await _authorised(() => _send('GET', path, raw: true)) as Uint8List;

  Future<dynamic> _authorised(Future<dynamic> Function() call) async {
    try {
      return await call();
    } on ApiException catch (e) {
      if (e.status != 401 || _refresh == null) rethrow;
      await _renew();
      return call();
    }
  }

  /// A refresh token works once, so only one renewal may run at a time.
  Future<void> _renew() => _refreshing ??= () async {
        try {
          final result = await _send('POST', 'auth/refresh', body: {'refreshToken': _refresh}, auth: false);
          await _accept(result as Json);
        } on ApiException catch (e) {
          if (e.status == 401) {
            await _forget();
            notifyListeners();
          }
          rethrow;
        }
      }()
          .whenComplete(() => _refreshing = null);

  Future<void> _accept(Json result) async {
    _access = result['accessToken'] as String;
    _refresh = result['refreshToken'] as String;
    user = result['user'] as Json;
    await _store.write('refresh', _refresh);
    notifyListeners();
  }

  Future<void> _forget() async {
    _access = null;
    _refresh = null;
    user = null;
    try {
      await _store.write('refresh', null);
      await _store.clearFiles();
    } catch (_) {/* nothing more can be done */}
  }

  Future<dynamic> _send(String method, String path, {Object? body, bool auth = true, bool raw = false}) async {
    final request = http.Request(method, Uri.parse('$server/api/v1/$path'));
    if (auth && _access != null) request.headers['Authorization'] = 'Bearer $_access';
    if (body != null) {
      request.headers['Content-Type'] = 'application/json';
      request.body = jsonEncode(body);
    }
    final http.Response response;
    try {
      response = await http.Response.fromStream(await _http.send(request).timeout(_timeout)).timeout(_timeout);
    } on TimeoutException {
      throw ApiException('The server took too long. Try again.');
    } catch (_) {
      throw ApiException('The server could not be reached. Check the address and your connection.');
    }
    if (response.statusCode >= 200 && response.statusCode < 300) {
      if (raw) return response.bodyBytes;
      if (response.bodyBytes.isEmpty) return null;
      try {
        return jsonDecode(utf8.decode(response.bodyBytes));
      } catch (_) {
        throw ApiException('The server gave an answer that could not be read. Check the address.');
      }
    }
    String? title;
    try {
      title = (jsonDecode(utf8.decode(response.bodyBytes)) as Map)['title'] as String?;
    } catch (_) {/* not a problem answer */}
    throw ApiException(
      title ??
          switch (response.statusCode) {
            401 => 'Sign in again.',
            403 => 'You are not allowed to do that.',
            404 => 'Not found. Check the server address.',
            429 => 'Too many tries. Wait a minute.',
            _ => 'Something went wrong (${response.statusCode}).',
          },
      response.statusCode,
    );
  }
}
