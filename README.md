<h1 align="center">CHAN SmartType AI</h1>
<p align="center"><b>한/영 키를 깜빡해도 치던 대로 치세요. 틀린 글자를 바로 고쳐 주는 Windows 프로그램입니다.</b></p>
<p align="center"><img src="docs/demo.svg" width="760" alt="dkssudgktpdy는 안녕하세요로, ㅗ디ㅣㅐ는 hello로, Slackdptj는 Slack에서로 바뀝니다"></p>
<p align="center"><a href="../../releases/latest"><b>⬇ 내려받기</b></a> · <a href="#시작하기">시작하기</a> · <a href="#내-입력은-안전한가요">개인정보</a> · <a href="#정확도">정확도</a></p>

> **English:** A Windows tray app that fixes Korean/English keyboard-mode mistakes as you type (`dkssud` → `안녕`, `ㅗ디ㅣㅐ` → `hello`). It runs entirely on your PC, has no network code, needs no admin rights and no installer.

한참 치고 고개를 들었더니 화면에 `dkssudgktpdy`가 찍혀 있던 적이 있다면, 이 프로그램이 그 일을 대신 고쳐 줍니다. 지우고, 한/영 키를 누르고, 다시 칠 필요가 없습니다.

## 이런 점이 편합니다

- **단어를 다 치기 전에 바뀝니다.** 보통 3~4번째 키에서 고치고 한/영 상태도 함께 바꿔 주므로 그대로 이어서 치면 됩니다.
- **양쪽 방향을 모두 고칩니다.** 영문 상태로 친 한글도, 한글 상태로 친 영어도 됩니다.
- **영어 뒤의 조사를 알아봅니다.** `Slackdptj`는 `Slack에서`, `ATSfmf`는 `ATS를`이 됩니다.
- **건드리면 안 되는 글자는 그대로 둡니다.** 이메일, 웹 주소, 파일 경로, Excel 수식, `220V` 같은 단위, 등록한 보호 단어가 해당합니다.
- **잘못 바뀌면 <kbd>Shift</kbd>를 두 번 톡톡 누르세요.** 원래대로 돌아가고, 그 단어는 다시 바꾸지 않습니다.

## 시작하기

1. [최신 배포판](../../releases/latest)에서 `CHAN-SmartType-AI.zip`을 받아 압축을 풉니다.
2. `ChanSmartType.exe`를 실행합니다. 설치 과정과 관리자 권한이 필요 없습니다.
3. 메모장에서 영문 상태로 `dkssudgktpdy`를 쳐 보세요.

설정 창은 처음 한 번만 저절로 열립니다. 창을 닫아도 작업표시줄 오른쪽 아래의 호랑이 아이콘으로 계속 동작합니다. 아이콘을 오른쪽 클릭하면 끄거나 종료할 수 있습니다.

**필요한 환경:** 64비트 Windows 10(1903 이상) 또는 11, Microsoft 한국어 입력기, 두벌식 자판. 실제 시험은 Windows 11에서 했습니다.

> [!IMPORTANT]
> **Word와 Excel에서는** `파일 → 옵션 → 언어 교정 → 자동 고침 옵션`의 **한/영 자동 고침**을 꺼 주세요. 두 기능이 같은 단어를 동시에 고치면 글자가 꼬입니다.

> [!NOTE]
> 전자서명이 없는 프로그램이라 처음 실행할 때 Windows 경고가 뜰 수 있고, 키 입력을 감지하는 방식 때문에 백신이 의심할 수도 있습니다. 회사 PC라면 보안 담당자에게 먼저 확인하세요. 직접 [빌드](#직접-빌드하기)해서 쓸 수도 있습니다.

## 내 입력은 안전한가요?

키 입력을 보는 프로그램이니 당연히 확인해야 할 질문입니다. 소스가 모두 공개되어 있어 직접 확인할 수 있습니다.

| 질문 | 답 | 확인할 곳 |
|---|---|---|
| 입력한 내용을 어디로 보내나요? | 아니요. 네트워크 통신 코드가 없습니다. | [`src`](src) |
| 입력한 문장을 저장하나요? | 아니요. 지금 치는 단어와 바로 앞 문맥만 메모리에 둡니다. | [`Corrector.cs`](src/Engine/Corrector.cs) |
| 파일로 남는 것은 무엇인가요? | 설정, 보호 단어, 제외 프로그램, **직접 취소한 단어**, **두 번 이상 스스로 고친 오타**입니다. 설정 창에서 보고 지울 수 있습니다. | [`Settings.cs`](src/App/Settings.cs) |
| 비밀번호 칸에서도 동작하나요? | 비밀번호 칸으로 확인되거나 입력창 종류를 확인할 수 없으면 교정하지 않습니다. 비밀번호 관리자와 제목에 은행·인증서 등이 있는 창에서도 쉽니다. | [`FocusGuard.cs`](src/App/FocusGuard.cs) |
| 클립보드를 쓰나요? | 아니요. | [`InputEngine.cs`](src/App/InputEngine.cs) |

설정 파일은 `%APPDATA%\CHAN SmartType\settings.json`에 있습니다.

## 정확도

**가상 시험:** Windows 입력기를 흉내 낸 환경에서 공개 말뭉치의 문장을 한/영 상태를 반대로 두고 입력했습니다. 실제 Windows에서 잰 정확도가 아니며, 쓰는 글에 따라 결과가 달라집니다.

| 상황 | 단어 수 | 바르게 나온 비율 |
|---|---:|---:|
| 한글을 영문 상태로 입력 | 33,423 | 99.96% |
| 한글을 영문 상태에서 Caps Lock을 켜고 입력 | 33,423 | 99.56% |
| 영어를 한글 상태로 입력 | 20,113 | 99.38% |
| 영어를 영문 상태로 입력 (그대로 두어야 함) | 20,113 | 99.92% |

**실제 Windows 11 시험:** 시험 프로그램이 키를 자동으로 보내고 화면의 글자를 비교했습니다. 일부는 1.1을 확정하기 직전 빌드로 쟀습니다.

| 입력한 곳 | 기대한 결과 |
|---|---:|
| 일반 입력창 | 91 / 91 |
| Microsoft Edge | 83 / 83 |
| Windows 11 메모장, Windows 설정, 실행 창 | 각 10 / 10 |
| Chrome 주소창 | 10 / 10 |
| ChatGPT 앱, 뮤즈 앱의 입력칸 | 각 10 / 10 |
| Excel (1건은 Excel 자동완성의 영향) | 11 / 12 |
| Word (한/영 자동 고침 끔, 1.0에서 시험) | 80 / 82 |

표에 없는 프로그램에서는 아직 시험하지 않았습니다. 메신저, CAD, ERP가 여기에 해당합니다.

## 알려진 한계

- `so`(내), `go`(해), `to`(새)처럼 양쪽 다 말이 되는 짧은 단어는 앞뒤 단어로 추측하므로 틀릴 수 있습니다.
- 프로그램이나 창을 연 직후의 첫 단어는 교정되지 않을 수 있습니다.
- **한컴 한글의 문서 본문은 지원하지 않습니다.** 자체 입력기를 써서 지금 한글인지 영문인지 알 수 없으므로 교정하지 않습니다.
- 관리자 권한으로 실행한 프로그램에서는 동작하지 않습니다.
- 명령 프롬프트와 일부 코드 편집기는 처음부터 제외되어 있습니다. 설정에서 바꿀 수 있습니다.
- 세벌식 자판은 지원하지 않습니다.

## 직접 빌드하기

[.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0) 이상이 필요합니다.

```powershell
dotnet build src/App -c Release -o out
.\out\ChanSmartType.exe
```

교정 사례 시험은 `dotnet run -c Release --project tools/Eval -- . . cases`로 돌립니다.

<details>
<summary>코드 구성과 전체 시험 방법</summary>

- `src/Engine`: 한영 판정과 교정 규칙. Windows 기능을 쓰지 않습니다.
- `src/App`: 키 감지, 입력창 확인(앱 안에 끼워 넣은 웹 화면 포함), 트레이와 설정 창
- `tools/Eval`: 가상 시험. 정확도 표를 다시 만들려면 [UD Korean-Kaist](https://github.com/UniversalDependencies/UD_Korean-Kaist), [UD Korean-GSD](https://github.com/UniversalDependencies/UD_Korean-GSD), [UD English-EWT](https://github.com/UniversalDependencies/UD_English-EWT)의 test 파일을 한 폴더에 `ko_kaist.conllu`, `ko_gsd.conllu`, `en_ewt.conllu`로 두고 `dotnet run -c Release --project tools/Eval -- . <폴더>`를 실행합니다.
- `tools/LiveTest`: 실제 Windows 입력 시험기. 실행하는 동안 키보드 입력을 자동으로 보냅니다.

</details>

## 의견과 오류 제보

잘못 바뀐 단어가 있으면 [이슈](../../issues)에 **친 글자, 나온 글자, 기대한 글자, 사용한 프로그램**을 적어 주세요. 이슈는 누구나 볼 수 있으니 개인정보나 업무 내용은 빼 주세요.

한/영 키를 덜 누르게 됐다면 오른쪽 위의 ⭐ **Star**로 알려 주세요. 다른 분들이 이 프로그램을 찾는 데 도움이 됩니다.

## 출처와 라이선스

- 한영 판정 엔진은 Jerry Ko 님의 macOS 입력기 [auto-hanyoung-ime](https://github.com/jaeheeko/auto-hanyoung-ime)(MIT)를 C#으로 옮기고 Windows에 맞게 고친 것입니다.
- 코드: [MIT](LICENSE)
- 언어 모델 `hanyoung.model`: 같은 저장소의 배포본이며 [CC BY-SA 4.0](LICENSE-MODEL.md)
- 호랑이 로고: MIT 적용 대상이 아닙니다.
