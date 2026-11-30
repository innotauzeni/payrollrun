import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'files_stub.dart' if (dart.library.io) 'files_io.dart' as files;

/// What the app keeps on the phone: the server address, the sign-in token and downloaded payslips.
abstract class Store {
  Future<String?> read(String key);
  Future<void> write(String key, String? value);
  Future<void> clearFiles();
}

class DeviceStore implements Store {
  // the phone's keystore: other apps and backups cannot read it
  static const _secure = FlutterSecureStorage();

  @override
  Future<String?> read(String key) => _secure.read(key: key);

  @override
  Future<void> write(String key, String? value) =>
      value == null ? _secure.delete(key: key) : _secure.write(key: key, value: value);

  @override
  Future<void> clearFiles() => files.clear();
}

class MemoryStore implements Store {
  final Map<String, String> values = {};

  @override
  Future<String?> read(String key) async => values[key];

  @override
  Future<void> write(String key, String? value) async => value == null ? values.remove(key) : values[key] = value;

  @override
  Future<void> clearFiles() async {}
}
