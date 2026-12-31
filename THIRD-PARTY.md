# Чужі складники Балакуна

Код Балакуна має ліцензію [MIT](LICENSE). Нижче те, що зробили інші. Умови цих складників не змінюються.

## Усередині програми

| Складник | Ліцензія | Текст |
|---|---|---|
| holos_onnx, частина [HolosTTS](https://github.com/patriotyk/HolosTTS) | MIT | [LICENSE](engine/vendor/holos_onnx/LICENSE) |
| [ipa-uk](https://github.com/lang-uk/ipa-uk) | MIT | [LICENSE](engine/vendor/ipa_uk/LICENSE) |
| [lilnormalizer-uk](https://github.com/skypro1111/lilnormalizer-uk), код | MIT | [LICENSE](engine/vendor/lilnormalizer/LICENSE) |
| [ukrainian-word-stress](https://github.com/lang-uk/ukrainian-word-stress), таблиця ознак і правила вибору в `engine/balakun` | MIT | [текст](licenses/ukrainian-word-stress.txt) |
| [Python 3.12](https://www.python.org/) | PSF | [текст](licenses/python.txt) |
| [NumPy](https://numpy.org/) | BSD-3-Clause та інші | у пакунку |
| [ONNX Runtime](https://onnxruntime.ai/) | MIT | у пакунку |
| [python-soundfile](https://github.com/bastibe/python-soundfile) | BSD-3-Clause | у пакунку |
| [libsndfile](https://github.com/libsndfile/libsndfile) (разом із вбудованими кодеками) | LGPL-2.1 | [текст](licenses/libsndfile-LGPL-2.1.txt) |
| [marisa-trie](https://github.com/pytries/marisa-trie) | MIT, BSD-2-Clause | у пакунку |
| cffi, pycparser, flatbuffers, protobuf, packaging, typing_extensions | MIT-0, BSD, Apache-2.0, PSF | у пакунках |
| Бібліотеки Microsoft Visual C++ | умови поширюваних файлів Microsoft | |
| [.NET 10](https://github.com/dotnet/runtime) і WPF | MIT | [текст](licenses/dotnet.txt) |
| [NAudio](https://github.com/naudio/NAudio) | MIT | [текст](licenses/NAudio.txt) |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) | Apache-2.0 | [текст](licenses/SQLitePCLRaw.txt) |
| [SQLite](https://sqlite.org/) | суспільне надбання | |
| [29 голосів](https://huggingface.co/datasets/Morkon/holos-voices-uk-cc0) | CC0-1.0 | |
| Музика | CC0 або суспільне надбання | джерела в [music.json](app/music/music.json) |

«У пакунку» означає, що текст ліцензії лежить у папці `engine` поруч із моделлю, куди програма розпаковує рушій під час першого запуску.

libsndfile підключено окремим файлом `libsndfile_x64.dll`. Його можна замінити власною збіркою в тій самій папці, а вихідний код є за посиланням.

## Завантажується з Hugging Face під час першого запуску

| Складник | Ліцензія |
|---|---|
| Модель [HolosTTS](https://huggingface.co/patriotyk/HolosTTS) | MIT |
| [ukrainian-stress-onnx](https://huggingface.co/twilezha/ukrainian-stress-onnx): моделі Stanza | Apache-2.0 |
| [ukrainian-stress-onnx](https://huggingface.co/twilezha/ukrainian-stress-onnx): словник наголосів і ukrainian-accentor | MIT |
| [lilnormalizer-uk](https://huggingface.co/skypro1111/lilnormalizer-uk) | Apache-2.0 |
