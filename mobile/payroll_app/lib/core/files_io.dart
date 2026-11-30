import 'dart:io';
import 'dart:typed_data';

import 'package:open_filex/open_filex.dart';
import 'package:path_provider/path_provider.dart';

Future<Directory> _folder() async => Directory('${(await getTemporaryDirectory()).path}/payslips');

/// Saves a document for viewing and opens it. Returns what went wrong, or null.
Future<String?> open(String name, Uint8List bytes) async {
  final folder = await _folder();
  await folder.create(recursive: true);
  final file = File('${folder.path}/${name.replaceAll(RegExp(r'[^A-Za-z0-9._-]'), '-')}');
  await file.writeAsBytes(bytes, flush: true);
  final result = await OpenFilex.open(file.path);
  return result.type == ResultType.done ? null : 'No app on this phone can open the PDF.';
}

/// Pay documents do not stay on the phone after signing out.
Future<void> clear() async {
  final folder = await _folder();
  if (await folder.exists()) await folder.delete(recursive: true);
}
