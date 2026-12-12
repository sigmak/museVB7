# VB7 컴파일러 + 폼 디자이너 (로드맵 3단계 완료: .frm → WinForms + 디자이너)

VB6 소스를 C#으로 생성하고 Roslyn으로 컴파일해, 프레임워크 종속
작은 exe/dll을 만드는 커맨드 라인 컴파일러다. 전체 계획은
`../VB7-ROADMAP.md`, 설계 배경은 `../VB7-COMPILER-DESIGN.md` 참조.

## 구조

```
src/VB7.Runtime/        런타임 라이브러리 (내장 함수, Err, 파일 입출력,
                        DotNet 폴백/JSON/HTTP, 헤드리스 컨트롤 스텁)
src/VB7.WinForms/       WinForms 래퍼 라이브러리 (VB6 컨트롤 이름/속성:
                        Caption/Value/ListIndex/AddItem, twips 좌표,
                        OLE 색상, MsgBox/InputBox 실제 대화상자)
src/VB7.Compiler.Core/  파서(기존 ANTLR 재사용) → AST → 의미 분석/코드 생성 → Roslyn
                        + FrmModel.cs (.frm 디자이너 모델/파서/직렬화,
                          폼 디자이너 3단계 B와 공유)
                        + WinFormsCodeGen.cs (.frm → WinForms 폼 생성)
src/vb7c/               커맨드 라인 도구 (.bas/.cls/.frm/.vbp)
src/VB7.Designer.Core/  디자이너 코어 (헤드리스, WinForms 의존 없음:
                        세션/선택/팔레트/스냅/속성 편집/핸들러 스텁/
                        vb7c 컴파일 명령 구성, Linux에서 테스트 가능)
src/VB7.Designer/       폼 디자이너 WinForms 셸 (컴포넌트 팔레트 +
                        캔버스 + Object Inspector, Windows 전용)
tests/VB7.Conformance/  적합성 하네스 (VB6 조각 컴파일·실행·대조)
tests/VB7.Samples/      샘플 10개 프로젝트 컴파일·동작 하네스 (헤드리스)
tests/VB7.WinFormsCheck/ .frm 왕복 + 샘플 WinForms 컴파일 검사
tests/VB7.DesignerCheck/ 디자이너 코어 검사 (샘플 .frm 왕복, 편집 연산,
                        핸들러 스텁, 편집본 WinForms 재컴파일)
samples/Hello.bas       샘플
```

기존 인터프리터 포크(`../fork/`)는 건드리지 않는다. 파서만 링크
참조로 재사용하고, 그 테스트 522개가 행동 명세다.

## 사용법

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet build VB7.slnx -c Release
# 폼 프로젝트 → win-x64 WinForms exe (프레임워크 종속)
dotnet src/vb7c/bin/Release/net10.0/vb7c.dll ../fork/examples/01-Calculator/Calculator.vbp /tmp/vb7out
# /tmp/vb7out: Calculator.exe(160,768) + Calculator.dll + runtimeconfig/deps.json
#              + VB7.Runtime.dll + VB7.WinForms.dll + 생성된 Calculator.cs
# Windows + .NET 10 Desktop Runtime에서 Calculator.exe 실행
# 헤드리스 dll 모드 (스텁 컨트롤, 어디서든 실행):
dotnet src/vb7c/bin/Release/net10.0/vb7c.dll ../fork/examples/01-Calculator/Calculator.vbp /tmp/vb7out --headless
# 콘솔/라이브러리:
dotnet src/vb7c/bin/Release/net10.0/vb7c.dll samples/Hello.bas /tmp/vb7out
dotnet /tmp/vb7out/Hello.dll
# 폼 디자이너 (Windows + .NET 10 Desktop Runtime에서 실행):
dotnet publish src/VB7.Designer -c Release -r win-x64 --self-contained false -o publish/designer
publish\designer\VB7.Designer.exe ..\fork\examples\01-Calculator\Form1.frm
# 디자이너의 Compile/Run(F5)은 같은 폴더의 vb7c.dll을 호출한다
# (퍼블리시/빌드 시 자동으로 복사됨). .frm 옆의 .vbp가 있으면
# 프로젝트 단위로, 없으면 폼 단독으로 컴파일한다.
```

생성된 C#이 출력 폴더에 남는다. 읽을 수 있는 코드가 나오는지
직접 확인할 수 있다. `InitializeComponent`는 .frm 값을 그대로
대입한다 (좌표는 twips, 색상은 OLE 정수 — 변환은 래퍼가 한다).

## 합격 검사

```bash
./run-conformance.sh
```

- 적합성 108/108 (언어 코어 + 오류 처리/파일/클래스/DotNet).
- 샘플 10/10 헤드리스 동작 (폼 코드는 `VBControl` 스텁 위에서 실행).
- WinFormsCheck 26/26: 샘플 .frm 11개 + 합성 폼의 파싱→직렬화→재파싱
  왕복 (디자이너 구간 바이트 수준 일치), 샘플 10/10 WinForms 컴파일,
  전 컨트롤 합성 폼 컴파일, apphost 패치 검증.
- DesignerCheck 20/20: 샘플 .frm 11개를 디자이너 세션으로 열어 저장하면
  파일 바이트 단위 동일, 팔레트 추가(유일 이름)/이동·크기(그리드 스냅)/
  다중 선택·정렬/z-order/복제·삭제/실행 취소/이름 변경(코드 참조·핸들러
  동시 변경)/타입 있는 속성 편집, 편집한 샘플의 WinForms 재컴파일,
  핸들러 스텁 생성(컨트롤 배열 Index 포함), vb7c 명령 구성.
- 크기 (프레임워크 종속): exe(apphost) 160,768 bytes, 샘플 dll
  4,608–6,656 bytes, `VB7.Runtime.dll` 53,760 bytes,
  `VB7.WinForms.dll` 42,496 bytes. 합쳐서 약 260KB.
  인터프리터 AOT exe 35MB와 비교하면 1% 미만이다.
- 디자이너 크기 (win-x64 프레임워크 종속 퍼블리시): exe(apphost)
  162,304 bytes + `VB7.Designer.dll` 56,832 + `VB7.Designer.Core.dll`
  54,272. 폴더 전체는 약 11.4MB인데 대부분 Roslyn(9.7MB, 컴파일러
  코어 참조 때문)이다. 배포 다듬기는 5단계.
- Linux에서는 컴파일+크기+헤드리스 코어까지만 검증된다. 실제 창 실행
  확인(샘플 exe와 디자이너 GUI)은 Windows에서 해야 한다
  (3단계 합격 기준의 남은 부분).

## 3단계 B 범위 (폼 디자이너)

호환되는 것은 `.frm` 저장 형식과 생성 코드이고, 도구 UI는 VB6 IDE
복제가 아니라 현대적인 디자이너다. 델파이의 컴포넌트 팔레트와
Object Inspector를 빌려 왔다.

- **코어/셸 분리**: `VB7.Designer.Core`(순수 net10.0)는 세션 상태
  전체를 가진다 — 열기/저장(코드 구간 원문 보존), 단일·다중 선택,
  팔레트 추가(VB6식 유일 이름 Command1…, 기본 크기/위치, 컨테이너·
  메뉴 중첩), 삭제/복제, 이동·크기(twips, 120 twips 그리드 스냅),
  정렬, z-order, 스냅샷 실행 취소/다시 실행, 더티 추적, 이름 변경 시
  코드 참조와 `<이름>_이벤트` 핸들러 동시 변경, 이벤트 핸들러 스텁
  생성, vb7c 컴파일 명령 구성·실행. WinForms 의존이 없어 Linux에서
  전부 테스트된다 (DesignerCheck 20/20).
- **팔레트**: Standard(Label/TextBox/CommandButton/CheckBox/
  OptionButton/ComboBox/ListBox/Frame/PictureBox/Timer/HScrollBar/
  VScrollBar) + Additional(Menu/DataGrid/Shape/Line/Image). 클릭으로
  추가하거나 캔버스로 드래그. 코드생성이 매핑하는 컨트롤만 제공하므로
  디자이너가 만든 폼은 항상 컴파일된다.
- **캔버스**: 폼과 컨트롤을 실제 `VB7.WinForms` 래퍼 컨트롤로 그려
  디자인 화면 ≈ 실행 화면. 선택 프레임+8방향 핸들, 드래그 이동/크기
  조절, 그리드 점 + 정렬 가이드선, 고무줄 다중 선택, 줌(50–200%),
  메뉴는 메뉴바 스트립, 타이머는 자리표시자. 더블클릭하면 기본 이벤트
  핸들러 스텁을 만들고 코드 뷰어를 연다.
- **Object Inspector**: 개체 선택 콤보, 검색 가능한 속성 그리드
  (이름/값, 불리언·열거형은 콤보, 색상은 더블클릭 색상 대화상자,
  값 형식은 VB6 그대로: True/False, `&H00BBGGRR&`, `#RRGGBB`,
  `vbRed`, 열거형 이름), Events 탭(핸들러 존재 표시, 더블클릭으로
  스텁 생성).
- **툴바/메뉴**: New/Open/Save, Undo/Redo, Duplicate/Delete,
  Bring to Front/Send to Back, Compile(Ctrl+Shift+B)/Run(F5),
  Snap 토글, Zoom. 컴파일 출력은 하단 출력 창에 표시되고, Run은
  만들어진 exe를 실행한다. PerMonitorV2 DPI 인식.
- 범위 밖: 코드 편집기 본체(간단 코드 뷰어만), 프로젝트 탐색기,
  디버거 — 4단계 통합 IDE. `.frx` 디자인 타임 그림은 표시하지 않는다.

## 3단계 A 범위 (.frm → WinForms)

- **.frm 모델** (`FrmModel.cs`): `Begin VB.Form ... End` 디자이너
  구간을 트리로 파싱한다. 중첩 컨테이너(Frame/PictureBox), 메뉴와
  서브메뉴, 컨트롤 배열(Index), `BeginProperty Font`, 문자열(겹따옴표),
  숫자/불리언(-1/0)/열거형, `&H` OLE 색상, `"x.frx":0000` 참조,
  `Object=` OCX 줄, 코드 구간 원문 보존. 직렬화는 VB6 레이아웃
  (3칸 들여쓰기, 속성 이름 16칸 정렬)으로 되돌리며 속성 순서를
  유지한다. 폼 디자이너(3단계 B)가 같은 모델을 편집한다.
- **컨트롤 매핑** (설계 §5): Label/TextBox/CommandButton→Button/
  ComboBox/ListBox/CheckBox(Value 0/1/2↔CheckState)/OptionButton→
  RadioButton/Frame→GroupBox/PictureBox/Image/Timer/HScrollBar/
  VScrollBar/Menu→MenuStrip+ToolStripMenuItem/DataGrid→DataGridView
  (기본)/Shape·Line(커스텀 페인트). 모르는 컨트롤 타입은 컴파일
  오류, 매핑 없는 속성은 생성 코드에 주석으로 남는다.
- **VB6 이름은 래퍼 라이브러리가 흡수한다**: 생성 폼 필드는
  `VB7.WinForms.Vb*` 타입이라 `Caption/Text/Value/ListIndex/
  ListCount/AddItem/RemoveItem/Clear/List(i)/Selected(i)/ItemData(i)/
  Enabled/Visible/Interval/Min/Max/SelStart/Locked/MultiLine` 등이
  사용자 코드에서 그대로 컴파일된다. `Left/Top/Width/Height`는
  twips, `BackColor/ForeColor`는 OLE 정수다. 폼도 마찬가지
  (`Me.Caption`, 맨몸 `Caption = ...`, `ScaleWidth`, `WindowState`).
- **이벤트**: `<Control>_Click/DblClick/Change(→TextChanged 등)/
  KeyPress(KeyAscii ByRef)/KeyDown/KeyUp/MouseDown/Up/Move(twips)/
  GotFocus/LostFocus`, `Form_Load→Load`, `Form_Unload/QueryUnload→
  FormClosing`(Cancel ByRef), `Form_Initialize`(생성자),
  `Form_Terminate→FormClosed`, `Timer→Tick`, 메뉴 Click, 컨트롤
  배열 핸들러 `cmd_Click(Index)`. 매핑 없는 VB6 이벤트 핸들러는
  컴파일 오류다.
- **기본 인스턴스**: `Form2.Show`, `Unload Me`, `Me.Caption` 동작.
  기본 인스턴스는 Unload 후 다음 참조에서 새로 만들어진다.
  시작 폼은 `.vbp`의 `Startup=` (없으면 첫 폼, `Startup="Sub Main"`도
  지원). `Program.Main`이 `Application.Run(StartupForm.Default)`.
- **exe 만들기**: SDK 퍼블리시 없이 Roslyn 컴파일 한 번 + apphost
  템플릿에 dll 이름/GUI 서브시스템 패치. Make가 가볍다.
- `MsgBox/InputBox`는 실제 WinForms 대화상자, `LoadPicture`/`RGB`/
  `QBColor` 지원. PictureBox/Form 그리기(Cls/Line/Circle/PSet/Point/
  Print, twips)는 영속 비트맵 표면으로 구현.

## 2단계 범위 (언어 완성)

- **오류 처리**: `On Error GoTo label / Resume Next / GoTo 0 / GoTo -1`,
  `Resume / Resume Next / Resume label`, `Err.Number/Description/
  Source/Clear/Raise`, `Error` 문. 프로시저 단위 상태 머신으로
  생성하며, VB6 오류 번호(0으로 나누기 11, 파일 없음 53 등)를 유지.
- **파일 입출력**: `Open For Input/Output/Append`, `Print #`,
  `Write #`, `Input #`, `Line Input #`, `Close/Reset`, `EOF`,
  `FreeFile`. UTF-8 텍스트만. Binary/Random은 오류 54.
- **클래스**: `.cls`, `Dim As New`, `Class_Initialize`, 인스턴스
  멤버, `Property Get/Let/Set`(인덱스 속성 포함), `Implements`,
  `Event/RaiseEvent/WithEvents`, `Me`, `Is Nothing`, `TypeOf ... Is`.
- **DotNet 직접 호출**: `DotNet.Call/New/Invoke/CallGeneric`의
  문자열 리터럴 타입/멤버를 컴파일 시점에 직접 C# 호출로 생성.
  `ref/out` 쓰기 되돌림, JSON, `HttpGet/HttpPost`(동기).
  허용 목록은 `System.*`만.
- 그 외: `With...End With`, `While...Wend`, `Erase`, `Like`,
  `Option Compare`, `Randomize`, `GoTo`, `Attribute` 무시,
  모듈 수준 `Public/Private` 변수, 컨트롤 배열(헤드리스 포함).

## 알려진 제한

- Windows 실행 검증이 남아 있다 (샘플 exe 창 표시, 타이머 틱, 메뉴,
  디자이너 캔버스 상호작용·DPI·Compile/Run). Linux에서는 컴파일/
  생성 코드/크기/디자이너 코어까지만 확인했다.
- `.frx` 바이너리(디자인 타임 Picture/Icon/List 항목)는 읽지 않는다.
  생성 코드에 주석으로 남고, 런타임 `LoadPicture`는 동작한다.
- DataGrid는 기본만: 배열 DataSource 복사 바인딩, Row/Col/Text,
  AddItem/RemoveItem/Clear. ADO/Recordset, Columns 컬렉션 없음.
- Shape 둥근 모서리/해치 FillStyle, Line DrawMode, ListBox
  Style=1(체크박스 목록), Frame BorderStyle=0은 근사/미매핑이다.
- `ScaleMode`가 twips가 아닌 폼은 twips로 생성된다 (주석 표시).
- 시작 폼을 닫으면 앱이 끝난다 (VB6는 다른 폼이 열려 있으면 계속
  실행). 기본 인스턴스 참조 시 `Form_Load`는 첫 Show 때 실행된다
  (VB6는 로드 시점).
- 컨트롤 배열 인덱스가 듬성듬성하면 빈 슬롯도 만들어진다
  (`Count`는 최대 인덱스+1).
- `Format` 부분집합, `Len` 저장 크기 의미, `CLng` Int32 범위,
  배열 2차원까지, UDT 필드 스칼라만, 이름 있는 인자 미지원.
- `Class_Terminate` 자동 호출 없음. `Dim As New` 즉시 생성.
- 범위 밖 문장/컨트롤은 조용히 틀리게 생성하지 않고 컴파일 오류를 낸다.
