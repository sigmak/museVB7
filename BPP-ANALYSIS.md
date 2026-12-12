# B++ (bpp) 분석 — VB7 베이스로 쓸 수 있는가

분석 대상: `builder-src_full_0_4doo.zip` (SourceForge `b-plus-plus`, 추출 위치 `~/workspace/vb7/bpp-analysis/builder-src_full/bpp/`)
분석일: 2026-12-12. 기존 VB7 포크는 건드리지 않았다.

## 결론 먼저

**B++를 VB7의 베이스로 삼는 것은 권하지 않는다.** 이유는 네 가지다.

1. **VB6이 아니다.** 문법은 VB 비슷하지만 언어 의미가 다르다(`Integer`가 32비트 `Long`의 별칭, 함수 반환은 `Result`, 오류는 `On Error`가 아니라 `Try/Catch/Throw`, 폼은 디자이너 모델이 아니라 코드로 `Create`하는 클래스). VB6 소스를 그대로 컴파일하는 도구가 아니다.
2. **백엔드가 죽은 툴체인이다.** 생성한 C++를 Borland C++ 5.5의 `bcc32`/`ilink32`/`tlib`/`brcc32`로 컴파일·링크한다. 32비트 Win32 전용이고, 사전 빌드된 `.obj`/`.lib`도 Borland 포맷이다. 현대 Windows/VS 2026 환경에서 이걸 되살리는 것 자체가 프로젝트 하나다.
3. **.NET과 정반대 방향이다.** 네이티브 코드 생성이라 .NET 지원은 C++/CLI나 COM interop을 새로 얹거나 코드 생성을 C#/IL로 다시 쓰는 일인데, 그건 지금 설계한 VB6→C# 트랜스파일러를 B++ 프론트엔드 위에 다시 만드는 것과 같다.
4. **IDE가 없다.** 커맨드 라인 컴파일러뿐이다. 델파이 같은 IDE는 어차피 새로 만들어야 하며, 그 작업량은 베이스 선택과 무관하게 동일하다.

B++에서 가져올 가치가 있는 것은 **아이디어**다: BASIC→C++ 트랜스파일이라는 접근 자체(우리 설계의 BASIC→C#과 같은 계열), 작은 네이티브 exe(샘플 70~100KB), 클래스/상속/이벤트를 BASIC 문법에 얹은 방식. 코드 자체를 포크하는 이득은 없다.

## 1. B++는 무엇인가

### 파이프라인

`bpp.exe` (버전 2.0.1, `src/bpp.h`)는 커맨드 라인 컴파일러다.

```
bpp [<options>] <module-name>
  -l  Compile library          -p  Dump C++ output only
  -h  Generate C++ header      -r  Don't produce debugging info
  -x  No Exception Handling    -c  Add COM support
```

동작: `.bpp` 모듈을 파싱해 C++ 소스(`<module>.cpp`)를 생성한 뒤, `src/parser.cpp`의 `parser::compile()`이 외부 도구를 `system()`으로 호출한다.

- 컴파일: `bcc32 -d -O2 -c -w- -WM <module>.cpp` (Borland C++ 5.5)
- 라이브러리: `tlib /P32 <module>.lib -+<module>`
- 링크: `ilink32 -Gn ... c0w32.obj`(GUI) / `c0x32.obj`(콘솔) + `lib\core\core.obj` + 모듈 `.obj` + `cw32mt.lib import32.lib` + 사용 모듈 `.lib`들
- 리소스: `brcc32`

즉 **BASIC → C++ → Borland 툴체인 → 네이티브 Win32 x86 exe/dll**이다. SourceForge 설명은 MinGW GCC 4.4.1도 지원한다고 하지만, 첨부된 이 소스에는 MinGW 경로가 없다(`grep`으로 확인, Borland 경로만 존재). 다른 배포본이 있을 수 있으나 이 zip 기준으로는 Borland 전용이다.

### 언어 문법 — VB6와 얼마나 가까운가

표면은 VB6와 닮았다: `Dim x As Long`, `Sub/Function`, `If/ElseIf/Else`, `Select Case`, `For/Next`, `Do/While/Loop`, `MsgBox`, `Declare ... Lib "kernel32"`, `Option Explicit`, 타입 접미사(`n&`, `ClassName$`), `&H` 16진 리터럴.

그러나 의미가 다른 지점이 많다. 실제 샘플(`samples/bform/test.bpp`):

```vb
USING BApp
USING BForms

Option Explicit
Option CONSOLE OFF
Option ApiString

Dim App As New BApplication
Dim Form1 As New BForm

Private Sub Form1_DblClick(Button As Long)
	MsgBox "Form1 DoubleClick!"
End Sub

Sub Main
	App.Create
	Form1.OnDblClick = AddressOf Form1_DblClick
	Form1.Caption = "B++ Test Application"
	Form1.Startup = True
	Form1.Style = wsSizable
	Form1.Create
	App.Run
	App.Destroy
End Sub
```

VB6와의 차이:

- 진입점이 `Sub Main` + `App.Create/Run/Destroy` 수동 관리. VB6의 폼 자동 로드 모델이 아니다.
- 이벤트는 `Form1_DblClick` 이름 규칙이 아니라 `Form1.OnDblClick = AddressOf ...`로 **명시적으로 연결**한다.
- 폼/컨트롤은 `Create`를 호출해야 실제로 생기고, 부모는 `Button1.Parent = Form1.hWnd`처럼 핸들로 지정한다(`samples/bbutton/test.bpp`). 디자이너가 만든 선언적 폼이 아니다.
- 함수 반환값은 함수 이름이 아니라 `Result` 변수에 넣는다(`samples/tests/funcs.bpp`, `except.bpp`).
- 오류 처리는 `On Error GoTo`가 아니라 `Try/Catch/Throw`다.
- `Integer`는 VB6의 16비트가 아니라 `Alias Integer = Type Long`(32비트)이다(`bin/System.bpp`).
- 클래스 선언과 구현이 분리돼 있다: `CLASS Dad EXTENDS OBJECT ... END CLASS` 뒤에 `SUB Dad.Useless ... END SUB`, `PROPERTY GET Dad.Name` 식이다(`samples/tests/oop.bpp`). 상속(`EXTENDS`), `Protected`, `Initialize/Terminate`가 있다.
- VB6에 없는 것: `USING`, `Option CONSOLE ON/OFF`, `ApiString`, `GENERIC` 메서드, `Collection`/`Dictionary` 내장, `[AND]` 같은 연산자 표기(`samples/tests/gui.bpp`).

요약하면 **VB6 방언이 아니라 VB에서 영감을 받은 별도 OOP BASIC**이다. SourceForge 설명도 "very similar to the Visual BASIC language"라고만 한다.

### 런타임 라이브러리

- `bin/System.bpp` / `library/System.bpp`: 내장 타입(`Byte/WORD/DWORD/SHORT/Long/Single/Double/Decimal/Boolean/String/ApiString/Variant`), `Object`/`ComObject`, `Stream`/`File` 클래스, 내장 함수 선언 약 100개(`Abs`, `Asc`, `Chr`, `InStr`, `IIf`, `CreateObject` 등). 파일 I/O는 VB6의 `Open ... For Input As #1`이 아니라 `File.Open(FileName, fmOpenRead)` 객체 방식이다.
- `library/Windows.bpp` (724KB): Win32 API 선언 모음. Microsoft 헤더에서 변환한 것으로, 파일 안에 Microsoft 저작권 고지가 그대로 남아 있다.
- `lib/`의 컨트롤 라이브러리: `BApp`, `BForms`, `BButtons`, `BChecks`, `BCombos`, `BEdits`, `BGroups`, `BLists`, `BMenus`, `BRadios`, `BStatics`, `BTimers`, `Sockets`. 각 `.bpp`(선언) + `.bpm`(모듈 정보) + 사전 빌드된 `.lib`(Borland 포맷).
- `library/core/`: `core.cpp/h`(런타임 코어), `stc.cpp`(콘솔 시작), `stw.cpp`(윈도우 시작). 사전 빌드 `.obj` 포함.

### 폼/GUI, .frm/.vbp

zip 안의 `Form1.frm`/`Project1.vbp`는 **B++가 읽는 입력이 아니다.** 열어 보면 VB6 프로젝트("Process libraries", `VersionCompanyName="Logos spol. s r. o."`)로, 라이브러리 처리용 보조 도구를 VB6로 만든 것이다. B++ 컴파일러 소스에는 `.frm` 파서가 없다. 즉 VB6 폼 파일을 읽는 기능은 없다.

GUI는 Win32 API 직접 호출(`samples/tests/gui.bpp`의 `RegisterClassEx`/`WindowProc`)이거나 `BForms` 등 클래스 라이브러리를 코드로 조립하는 방식이다. 디자이너는 없다.

COM은 있다: `-c` 옵션, `ComObject`, `CreateObject`, 샘플 `bcom_ado`, `bcom_wmi`, `bcom_word`, `bdbedit`(ADO). VB6의 COM 세계와는 닿아 있다.

### IDE, 활동 시기, 라이선스

- **IDE 없음.** 커맨드 라인 컴파일러와 `make.bat`뿐이다. SourceForge 설명의 "B++ Builder"는 이 zip에 포함돼 있지 않다(디자이너/에디터 관련 파일 없음).
- **시기**: zip 안 파일 날짜는 대부분 2010-10-21~29, 일부 2002~2003. SourceForge 페이지는 마지막 업데이트가 약 11년 전(2013~2015년경)으로 표시된다. 사실상 중단된 프로젝트다.
- **라이선스**: zip 안에 라이선스 파일이 없다. SourceForge 프로젝트 페이지는 **Fair License**로 표시한다. Fair License는 사용/수정/재배포를 허용하되 저작권 고지 유지를 요구하는 관대한 라이선스라, 포크 자체는 법적으로 가능하다고 본다. 단, (1) zip 안에 고지 문구가 없어 원본 고지를 어디서 가져와야 하는지 확인이 필요하고, (2) `Windows.bpp` 등 Microsoft 헤더 변환물과 Borland 런타임(`cw32mt.lib` 등, zip에 없음)은 별도 권리 문제가 있다. 재배포하려면 이 부분은 교체/제거가 필요하다.

## 2. 소스 구조와 빌드 가능성

- 컴파일러 소스: C++ (`src/` 7개 `.cpp` + 헤더, 총 약 6,100줄. `parser.cpp` 하나가 95KB로 대부분). VC6 시대 프로젝트 파일(`bpp.dsp`/`bpp.dsw`, "Microsoft Developer Studio")이 들어 있다.
- 전체 zip: 파일 6,901개, 66MB. 그러나 대부분이 사전 빌드 산출물(`.obj` 3,282개, `.cpp` 3,295개 중 다수가 라이브러리 생성물/복제본)과 `lib/`·`library/` 중복 트리다. 실제 손으로 쓴 코드는 컴파일러 6천 줄 + 런타임 코어 + `.bpp` 라이브러리 선언(약 35,000줄, 대부분 `Windows.bpp` API 선언)이다.
- 코드 품질: 단일 거대 파서 파일, 전역 상태, `system()` 문자열 명령 조립, 주석에 기여자 이름("added by anthonius")이 섞인 개인 프로젝트 스타일. 테스트는 샘플 실행 파일 수준이고 자동화 테스트는 없다.
- **오늘 빌드 가능한가**:
  - 컴파일러 자체: 이 Linux VM에서 `g++ -std=gnu++98`로 시도하면 바로 실패한다. 예: `table.h`의 템플릿 의존 이름(`reverse_iterator`에 `typename` 누락), `CLK_TCK` 미선언 등 VC6/Borland 시대 C++라 현대 컴파일러에서 수정 없이 안 된다. 고치는 것 자체는 어렵지 않지만(수십 곳 수준으로 추정), 그다음이 문제다.
  - 생성 코드 컴파일/링크: Borland C++ 5.5(`bcc32`/`ilink32`/`tlib`/`brcc32`)와 Borland 런타임 라이브러리, Borland 포맷 `.obj`/`.lib`가 필요하다. Borland C++ 5.5는 2000년 무료 배포 후 단종됐고, 32비트 전용이며, 현대 Windows SDK 헤더/라이브러리와 호환되지 않는다. MSVC나 MinGW로 바꾸려면 생성 C++ 코드의 Borland 의존(런타임 코어, 시작 오브젝트 `c0w32.obj`, `cw32mt.lib`)을 전부 교체해야 한다.
  - 실행 확인: `bin/bpp.exe`와 샘플 exe는 PE32 x86 Windows 실행 파일이라 이 VM에서 실행할 수 없다(Wine 없음). 샘플 exe 크기는 70~104KB로, 네이티브 단일 exe라는 장점은 실재한다.

## 3. VB6 호환성 격차

현재 VB7(인터프리터, 테스트 522개)과 비교하면 B++는 방향이 다르다.

| 항목 | B++ | 현재 VB7 |
|---|---|---|
| VB6 `.frm`/`.vbp` 읽기 | 없음 | 있음 |
| 폼/컨트롤 모델 | 코드로 `Create`, `AddressOf` 이벤트 연결 | VB6 이름 규칙 이벤트, 디자이너 |
| 클래스/상속 | 있음 (`EXTENDS`, 선언/구현 분리) | 클래스 있음, 상속 없음(VB6도 없음) |
| `Implements` | 없음 | 있음 |
| 이벤트 | `Event`/`RaiseEvent` 흔적 있음, `WithEvents` 없음 | `Event/RaiseEvent/WithEvents` 있음 |
| 오류 처리 | `Try/Catch/Throw` (VB6 아님) | `On Error/Resume/Err` (VB6) |
| UDT(`Type`) | 있음 | 있음 |
| `Enum` | 있음 | 있음 |
| `Property Get/Let/Set` | 있음 (`PROPERTY GET/SET`) | 있음 |
| `ByRef/ByVal`, `Optional` | 있음 | 있음 |
| `ParamArray` | 없음 | 있음 |
| 파일 I/O | 객체 방식 (`File.Open`) | VB6 `Open/Print #/Input #` |
| 내장 함수 | 약 100개 선언, VB6와 이름/의미 차이 있음 | P0 38개 + `RGB` 등 VB6 의미 |
| `Declare` (Win32 API) | 있음, 강점 | 없음 (DotNet 다리로 대체) |
| COM | 있음 (`CreateObject`, ADO 샘플) | 없음 |
| 컨트롤 | 버튼/체크/콤보/에디트/리스트/메뉴/라디오/스태틱/타이머/폼 | VB6 컨트롤 13종 + DataGrid 등 |
| 데이터 | ADO/ODBC 샘플 | 배열 기반 DataGrid |

핵심: B++는 VB6 호환을 목표로 한 적이 없는 별도 언어라, VB6 소스를 가져오는 순간 문법·의미 변환 작업이 새로 생긴다. 지금 VB7이 이미 확보한 VB6 의미(테스트 522개로 고정된 것)를 B++ 베이스에서는 처음부터 다시 맞춰야 한다.

## 4. .NET 지원 가능성

B++ 산출물은 네이티브 Win32 코드다. .NET을 붙이는 길은 셋이다.

1. **C++/CLI로 생성 코드 컴파일**: 생성 C++를 `/clr`로 컴파일하면 .NET 어셈블리를 참조할 수 있다. 그러나 Borland 전용 런타임/시작 코드/`.lib`를 MSVC로 교체하는 작업이 선행돼야 하고, B++ 타입 시스템(`String`, `Variant`, `Object`)과 .NET 타입 사이의 변환층을 새로 설계해야 한다. 사실상 백엔드 교체다.
2. **COM interop**: .NET 어셈블리를 COM으로 노출해 B++의 COM 지원으로 부르는 방법. 동작은 하지만 등록(regasm), 타입 라이브러리, 배포가 번거롭고 "VB6 코드에서 .NET을 자연스럽게 쓴다"는 목표와 거리가 멀다.
3. **코드 생성을 C#/IL로 재타깃**: B++ 파서는 그대로 두고 백엔드만 C# 생성으로 바꾸는 방법. 그런데 B++ 문법이 VB6와 다르므로, 결과물은 "VB6가 아닌 B++ 언어를 .NET에서 돌리는 것"이 된다. VB6 호환을 원하면 프론트엔드도 VB6로 바꿔야 하고, 그러면 남는 B++ 코드는 거의 없다. 이게 바로 지금 설계한 VB6→C# 트랜스파일러다.

어느 길이든 **B++를 베이스로 삼아 얻는 .NET 이득은 없다.** .NET이 목표면 처음부터 .NET을 타깃으로 설계된 구조(트랜스파일러 설계)가 짧다.

## 5. 델파이 같은 IDE 가능성

B++에는 IDE/디자이너/에디터가 전혀 없다. 델파이 같은 IDE(폼 디자이너 + 컴포넌트 팔레트 + 속성 창 + 코드 에디터)는 베이스와 무관하게 새로 만들어야 한다.

재사용 후보:
- 현재 VB7의 Avalonia 디자이너: 이미 동작하지만 Avalonia 무게와 VB6 폼 모델에 묶여 있다.
- 트랜스파일러 설계의 WinForms 디자이너: Windows 전용, 가볍고, 생성 코드와 폼 모델이 일치한다.

B++ 베이스를 택하면 IDE는 B++의 코드 조립식 폼 모델(`Create`, `AddressOf` 연결)을 디자이너로 표현해야 하는데, 이는 VB6/델파이식 선언적 폼 모델과 맞지 않아 디자이너 설계부터 새로 해야 한다. IDE 노력은 B++ 베이스가 오히려 더 든다.

## 6. 비교와 권고

| 항목 | B++ 베이스 | VB6→C# 트랜스파일러 설계 |
|---|---|---|
| exe 크기 | 70~104KB 네이티브 단일 exe (실측 샘플) | 약 169KB (PoC 실측, 프레임워크 종속) |
| 속도 | 네이티브, 빠름 | JIT, 실용상 충분. AOT 옵션도 가능 |
| VB6 충실도 | 낮음. 별도 언어, `.frm` 못 읽음 | 높음. 기존 파서+테스트 522개가 명세 |
| .NET 이야기 | 없음. 새로 얹어야 함 | 기본값. 생성 코드가 .NET 직접 사용 |
| IDE 노력 | 디자이너부터 새로, 폼 모델 불일치 | WinForms 디자이너 새로 (동일), 폼 모델 일치 |
| 툴체인 | Borland 5.5 단종, 32비트, 사전 빌드 `.lib` 의존 | .NET 10 SDK + Roslyn, VS 2026 |
| 라이선스 | Fair License(추정), 고지 부재, MS 헤더 변환물 포함 | 자체 코드 + MIT 포크 자산 |
| 유지보수 | 중단 11년, VC6 시대 C++, 테스트 없음 | 현재 코드베이스, 테스트 522개 |

**권고: B++ 포크는 하지 말고, 트랜스파일러 설계를 계속한다.** B++의 매력(작은 네이티브 exe)은 트랜스파일러 PoC가 이미 같은 수준(169KB)으로 달성했고, B++의 단점(VB6 아님, 죽은 툴체인, .NET 없음, IDE 없음)은 전부 VB7 목표와 충돌한다.

하이브리드 옵션: B++에서 **개념만** 가져온다.
- BASIC→고급 언어 트랜스파일이라는 검증된 접근 (이미 설계에 반영됨)
- `Declare`로 Win32 API를 직접 부르는 감각 → 생성 C#의 P/Invoke로 대응
- 클래스 라이브러리를 언어 자체(`.bpp` 모듈)로 쓰는 방식 → VB7 런타임 라이브러리 설계 참고
- 네이티브 단일 exe가 꼭 필요해지면, 트랜스파일러 산출물을 NativeAOT로 퍼블리시하는 옵션을 나중에 추가 (B++ 없이 가능)

## 7. 그래도 B++ 베이스를 택한다면 (단계 계획)

권하지 않지만, 택할 경우의 최소 경로와 합격 기준이다.

1. **툴체인 현대화**: 컴파일러 소스를 현대 C++로 빌드 가능하게 수정, 생성 코드를 MinGW-w64 또는 MSVC로 컴파일/링크하도록 백엔드 교체, 런타임 코어(`core.cpp`, 시작 코드) 재작성. 합격: 샘플 `bform`이 현대 툴체인으로 빌드돼 Windows에서 실행.
2. **VB6 프론트엔드**: `.frm`/`.vbp` 파서, VB6 의미(`On Error`, `Result`→함수명 반환, `Integer` 16비트, 이름 규칙 이벤트) 도입. 합격: 기존 샘플 10개 중 폼 있는 것들이 변환 없이 컴파일.
3. **.NET 연동**: C++/CLI 백엔드 또는 COM interop 중 택일, 타입 변환층 설계. 합격: VB6 코드에서 `System.IO.File.ReadAllText` 상당 호출 동작.
4. **IDE**: 폼 디자이너/속성 창/에디터 신규 개발. 합격: 디자이너로 만든 폼이 Make로 exe가 됨.

솔직한 작업량: 1단계만 해도 수 주, 전체는 트랜스파일러 설계 전체보다 크다. 2단계가 끝나면 B++ 원본 코드는 파서 골격 정도만 남는다.

## 부록: 확인 방법

- 추출: `~/workspace/vb7/bpp-analysis/builder-src_full/bpp/` (파일 6,901개, 66MB)
- 파이프라인: `src/parser.cpp` `parser::compile()`의 `bcc32`/`tlib`/`ilink32`/`brcc32` 호출
- 문법 샘플: `samples/bform/test.bpp`, `samples/bbutton/test.bpp`, `samples/tests/oop.bpp`, `samples/tests/except.bpp`, `samples/tests/gui.bpp`
- 빌드 시도: Linux `g++ -std=gnu++98`로 컴파일러 소스 빌드 실패 확인 (`table.h` 템플릿 오류, `CLK_TCK` 미선언). exe 실행은 PE32 Windows 바이너리라 이 VM에서 불가.
- 라이선스: zip 내 라이선스 파일 없음. SourceForge 프로젝트 페이지 표시 Fair License, 마지막 업데이트 약 11년 전 (웹 검색 확인).
