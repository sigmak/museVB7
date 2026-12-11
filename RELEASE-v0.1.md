# VB7 v0.1 릴리스 노트 (2026-12-11)

VB6 호환 인터프리터 + IDE 포크(AvaloniaVisualBasic6 기반, .NET 10)의 첫 릴리스.
목표: **VB6 문법·폼 모델 유지 + .NET 라이브러리 사용 가능**. VB.NET이 아니며,
네이티브 컴파일러가 아니다. 실행은 인터프리터 방식이다.

- 저장소: `sigmak/museVB7` (브랜치 `main`, `vb7/net10` — v0.1 시점 동일 커밋)
- 테스트: `AvaloniaVisualBasic.Runtime.Tests` **448/448 통과** (기존 428 + 코퍼스 20)
- 호스트: .NET 10 SDK, Windows + Visual Studio 2026 Community 기준

## v0.1에 들어간 것

| 마일스톤 | 내용 |
|---|---|
| M1 | .NET 10 단일 타깃(net10.0), Avalonia 11.3.13, Classic 11.3.0.3, Dock 11.3.0.12. ANTLR 생성 파일 6개 체크인 — Windows 빌드에 Java/ANTLR jar 불필요. Windows 전용 솔루션 `AvaloniaVisualBasic.Windows.sln` |
| M2 | 언어 P0: 내장 함수 38개(`Left/Right/Mid/Trim/InStr/Replace/Split/CStr/CInt/...`), `Const`, `#date#` 리터럴, `On Error GoTo`/`Resume`/`Err`, 파일 I/O(`Open/Print #/Input #/Line Input #/Close/EOF/FreeFile`, UTF-8 텍스트), `With`, `While...Wend`, `Erase`/`ReDim Preserve`, `Option Compare`, `Enum`, `Type`(UDT), `Like`, `Randomize`, `ByRef`/`ByVal`/`ParamArray`, `Property Get/Let/Set`, 재귀·함수 파라미터 바인딩 |
| M3 | 컨트롤 P0 속성·이벤트: ComboBox/ListBox(`AddItem`/`RemoveItem`/`List`), TextBox(`MultiLine`/`MaxLength`/`SelStart`/`SelText`/`Locked`), CommandButton(`Default`/`Cancel`), CheckBox/OptionButton `Value`, Timer, ScrollBar, Frame, Menu(`Click`, 서브메뉴), PictureBox(`LoadPicture`, `Line`/`Circle`/`PSet`/`Point`, `Cls`), DataGrid 런타임 컨트롤(`DataSource`, `Row`/`Col`/`Text`, `AddItem`, `Click`) |
| M4 | .NET 다리 v0.1 (`DotNet.Call`/`New`/`Invoke`/`JsonSerialize`/`JsonDeserialize`/`HttpGet`, `System.*` 허용 목록, .NET 예외 → VB6 `Err` 번호 매핑). `Declare` 대체: `DotNet.Call("System.Environment", "TickCount")` |
| M5 | v0.1 릴리스: publish 확인, 회귀 코퍼스 10개(`examples/`), 본 문서 |

## Windows에서 빌드·퍼블리시 (VS 2026)

```powershell
# .NET 10 SDK 확인
dotnet --list-sdks

# 기준 빌드 + 테스트
dotnet build AvaloniaVisualBasic.Windows.sln -c Release
dotnet test AvaloniaVisualBasic.Runtime.Tests/AvaloniaVisualBasic.Runtime.Tests.csproj -c Release

# 퍼블리시 (출력 폴더는 먼저 비울 것 — publish는 오래된 파일을 지우지 않음)
Remove-Item -Recurse -Force bin, bin\standalone -ErrorAction Ignore
dotnet publish AvaloniaVisualBasic.Desktop -c Release -f net10.0 -o bin/
dotnet publish AvaloniaVisualBasic.Standalone -c Release -f net10.0 -o bin\standalone\ -p:PublishAot=false
```

- **Standalone은 AOT를 끄고 퍼블리시할 것** (`-p:PublishAot=false`).
  기본값(`PublishAot=true`)은 v0.1에서 실패한다 — M4의 .NET 다리가 리플렉션을
  쓰는데, 트리밍 분석 오류(IL2070/IL2075)가 AOT 컴파일을 중단시킨다
  (아래 "알려진 제한" 참고). AOT는 v0.1 필수 조건이 아니다.
- Linux VM에서 측정한 v0.1 퍼블리시 산출물: Desktop `bin/` 139 MB(파일 58개),
  Standalone(no-AOT) `bin/standalone/` 108 MB(파일 227개). 둘 다 framework-dependent
  형태이며, 이 VM에서는 `DOTNET_ROOT=$HOME/.dotnet`이 필요했다(비표준 설치 경로).
  Windows + VS 2026에서는 `win-x64` self-contained 퍼블리시가 최종 형태다.
- IDE에서 exe 만들기: File > Make Project — 네이티브 컴파일이 아니라
  `AvaloniaVisualBasic.Standalone.exe` 복사본 + 사용자 프로젝트를 zip으로 묶어
  `.dll`로 바꾼 것이다. 실행 시 같은 폴더에 `av_libglesv2.dll`,
  `libHarfBuzzSharp.dll`, `libSkiaSharp.dll`이 필요하다. DLL/ActiveX DLL/OCX는
  만들 수 없다.

## 회귀 코퍼스 결과 (10개, `examples/`)

각 샘플은 실제 VB6 프로젝트(`.vbp` + `.frm` + `.bas`)이며,
`AvaloniaVisualBasic.Runtime.Tests/SampleCorpusTests.cs`(20개 테스트)가
디스크의 샘플 파일을 직접 읽어 인터프리터로 실행한다.

| # | 샘플 | Headless 검증 | 결과 |
|---|---|---|---|
| 1 | Calculator (사칙연산, `Val`, `Format`) | 폼 핸들러 실행, 12+3=15, 10/0 → `Error` | 통과 |
| 2 | Notepad (파일 저장/읽기, 멀티라인 TextBox) | 저장→읽기 라운드트립, `Line Input #` | 통과 |
| 3 | To-Do List (ListBox `AddItem`/`RemoveItem`/`Clear`) | 추가·삭제·초기화, 빈 입력 무시 | 통과 |
| 4 | Clock (Timer, `Now`, `Format`) | `Form_Load` + `Timer1_Timer` 직접 구동, `HH:mm:ss`/`yyyy-MM-dd` 확인 | 통과* |
| 5 | File Copy (`DotNet.Call` → `System.IO.File`) | 복사 확인, 없는 원본 → `Error 53` | 통과 |
| 6 | JSON Reader (`DotNet.JsonSerialize`/`JsonDeserialize`) | 직렬화·역직렬화 + 파일에서 읽기 | 통과 |
| 7 | HTTP GET (`DotNet.HttpGet`) | localhost 서버 응답 표시 (인터넷 미사용) | 통과 |
| 8 | Array Sort (배열·정렬, `ByRef`) | 버블 정렬, 폼 경로 `10,3,3,1` → `1,3,3,10` | 통과 |
| 9 | Error Handling (`On Error GoTo`, `Err`) | `10 \ 0` → Err 11, 없는 파일 → Err 53 | 통과 |
| 10 | Form Navigation (`Form.Show`, `Unload`) | 두 폼 역직렬화 + Nav 상태 모듈만 | **부분 통과** |

\* 4번의 실제 1초 틱은 실행 중인 폼이 필요해서 Windows에서 확인해야 한다.
10번은 `Form2.Show`/`Unload Me`를 인터프리터가 아직 실행하지 못하므로
(아래 참고) 폼 전환 자체는 Windows 실행이 필요하다.

## 알려진 제한 (v0.1)

### M5 코퍼스 작업에서 새로 확인된 것

- **Standalone AOT 퍼블리시 실패**: `DotNetBridge.cs`의 리플렉션
  (`Assembly.GetType`, `GetMethods`, `GetConstructors`, `GetProperty`)이
  트리밍 분석 오류 IL2070/IL2075를 내고, `TreatWarningsAsErrors=true`라
  AOT 컴파일(ilc)이 중단된다. M1 때는 AOT 퍼블리시가 됐지만 다리가 없던
  상태였다. v0.1은 `-p:PublishAot=false`로 배포한다. (향후 대응:
  `DynamicallyAccessedMembers` 어노테이션 추가 또는 해당 경고를
  `WarningsNotAsErrors`에 넣는 것 — M6 이후 검토)
- **`Attribute` 문 미구현**: 실제 VB6 `.frm`/`.bas` 파일 첫머리의
  `Attribute VB_Name = ...` 줄은 인터프리터가 `NotImplementedException`을
  던진다. v0.1 샘플은 이 줄을 빼고 작성했다. IDE 자체 시리얼라이저는
  `Attribute` 줄을 쓰지 않으므로 IDE에서 만든 파일은 문제없다.
- **모듈 레벨 `Public`/`Private` 변수 미지원**: `Public x As String`은
  PrePass에서 "non dim variables not supported"로 실패한다. `Dim`을 쓸 것.
- **`Call <일반 Sub>()` 파싱 불가**: `Call cmdAdd_Click()`은 문법 오류다.
  핸들러 호출은 괄호 없는 형태(`cmdAdd_Click`)로 쓸 것.
  `Call DotNet.Call(...)` 같은 멤버 호출 형태는 된다.
- **변수 파일 번호 미지원**: `Open ... As #f`(`FreeFile` 관용구)는
  `#f`를 파일 번호 리터럴로 파싱해 `int.Parse("f")`에서 실패한다.
  리터럴 `#1`을 쓸 것.
- **0으로 나누기 의미론 차이**: 부동소수 나눗셈(`/`)은 0으로 나눠도
  VB6의 Err 11이 아니라 .NET처럼 `Infinity`를 반환한다. 정수 나눗셈(`\`)도
  피연산자가 실수면 조용히 `2147483647`을 반환한다. Err 11이 나는 것은
  정수 피연산자의 `\`뿐이다. 샘플 9는 그래서 `CLng` 변환 후 `\`를 쓴다.
- **`Form.Show`/`Unload` 미구현**: 코드에서 `Form2.Show`를 실행하는 경로가
  없고, `Unload`는 `NotImplementedException`을 던진다. 시작 폼 표시는
  `VBLoader`가 담당하므로 앱 실행 자체는 된다.

### 이전 마일스톤에서 이어지는 제한 (BUILD-LOG §6–§12 요약)

- 언어: `Len`은 저장 크기 의미론, `CLng`은 Int32 범위 밖에서 오버플로,
  `Format`은 부분 집합, `DateDiff`의 `"w"`/`"ww"`는 온전한 주 단위,
  `ByRef` UDT 필드는 ByVal로 동작, 이름 있는 인수(named arguments) 미지원,
  클래스/인스턴스 모델(`obj.Prop`, `Dim x As New MyClass`) 없음,
  UDT 필드는 스칼라만, `Enum` 값은 정수 리터럴만,
  `Event`/`RaiseEvent`/`WithEvents` 미구현, `Declare` 파싱 미구현
  (.NET 다리로 대체), `If Check1.Value Then` 형태는 아직 실패한다.
- 파일 I/O: UTF-8 텍스트만. Binary/Random 모드는 오류 54,
  `Put`/`Get`/`Seek`/`Lock` 미구현. `Err.LastDllError`는 스텁(0 반환),
  `With New` 미지원.
- 컨트롤: `ItemData` 미지원, 컨트롤 배열 범위 밖, PictureBox 비트맵
  렌더링·`.frx` 내장 그림은 Windows 실행으로 확인 필요,
  DataGrid는 `Columns` 컬렉션·ADO/Recordset 바인딩 없음,
  `DataSource`는 쓰기 전용 복사본(라이브 바인딩 아님).
- .NET 다리: `ref`/`out` 파라미터, 제네릭 메서드, 정적 프로퍼티 setter,
  인덱스 프로퍼티 미지원. .NET `long`은 Int32에 맞으면 VB6 Integer,
  아니면 Double. `HttpGet`은 동기 전용, POST/헤더 없음.
- 이름·상표: "VB7"/"Visual Basic" 이름과 원본 아이콘 권리는 Microsoft에 있다.
  공개 배포용 이름은 따로 정해야 한다(내부 코드네임으로만 "VB7" 사용).

## Windows v0.1 릴리스에 아직 남은 것

1. **Windows + VS 2026 검증**: `AvaloniaVisualBasic.Windows.sln` 빌드,
   테스트 448/448, `win-x64` self-contained 퍼블리시(Desktop + Standalone
   no-AOT), 두 앱 실행 확인.
2. **코퍼스 10개 Windows 실행**: IDE에서 각 `.vbp`를 열어 Run —
   특히 4번(타이머 틱), 7번(실제 HTTP), 10번(폼 전환)은 headless에서
   끝까지 확인하지 못했다. 2번은 `notes.txt`가 프로젝트 폴더에 생긴다.
3. **릴리스 산출물**: 퍼블리시 폴더 zip + 본 노트 + README 업데이트
   (README는 v0.1 릴리스 시점에 M5 상태로 고칠 것 — 이번 단계에서는
   건드리지 않았다).
4. **AOT 재검토**(선택): 다리에 `DynamicallyAccessedMembers`를 달아
   AOT 퍼블리시를 복원할지, v0.1은 no-AOT로 갈지 결정.
