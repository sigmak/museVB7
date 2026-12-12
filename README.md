# museVB7

vb6 문법에 .net을 지원되는 IDE 툴

VB6 문법과 폼 모델을 유지하면서 .NET 10 위에서 동작하는 VB6 호환 IDE입니다. VB.NET이 아닙니다.

원본은 BAndysc/AvaloniaVisualBasic6입니다. C#과 Avalonia로 만든 클래식 VB6 IDE와 언어의 재현이며, 이 저장소는 그 포크를 .NET 10으로 옮긴 VB7 프로토타입입니다.

## 현재 상태 (M7 2단계 완료)

- .NET 10 단일 타깃 (`net10.0`)
- Avalonia 11.3.13, Classic.Avalonia 11.3.0.3, Dock 11.3.0.12, CommunityToolkit.Mvvm 8.4.0
- 빌드: 경고 0개, 오류 0개
- 테스트: 522/522 통과 (net10.0)
- M7 2단계 커밋: `main` `af4c892`, `vb7/net10` `539536f`
- M7 2단계에서 추가된 것: Make Project 때 IDE가 프로젝트 코드에서 `DotNet.Call`/`New`/`Invoke`/`CallGeneric`/`JsonDeserialize`의 타입 이름(문자열 리터럴, 제네릭 타입 인자 포함)을 자동으로 찾아, AOT 루트 디스크립터에 없는 타입이 있으면 확인을 받은 뒤 자동으로 추가하고 Standalone을 다시 퍼블리시한 뒤 exe를 만듭니다. 새 타입이 없으면 다시 퍼블리시하지 않습니다. 사용자가 `ILLink.Descriptors.xml`을 직접 고칠 필요가 없습니다 (변수나 문자열 결합으로 만든 타입 이름은 찾을 수 없어 `Err` 429가 날 수 있습니다)
- M7 1단계에서 추가된 것: Standalone AOT 퍼블리시 복구 — .NET 다리에 트리밍 어노테이션을 달고, 다리가 쓰는 `System.*` 타입을 루트 디스크립터로 보존하고, JSON을 리플렉션 없이 다시 써서 AOT 네이티브 exe가 만들어짐 (Linux 측정 exe 35MB, 기존 단일 파일 87MB 대비 약 60% 감소)
- M2에서 추가된 것: P0 내장 함수 38개, `Const`, `#날짜#` 리터럴, `On Error GoTo`/`Resume`/`Err`, 파일 입출력, `With`, `While...Wend`, `Erase`/`ReDim Preserve`, `Option Compare`, `Enum`, `Type`, `Like`, `Randomize`, 함수/프로시저 인자 바인딩, `ByRef`/`ByVal`, `ParamArray`, `Property Get/Let/Set`
- M3에서 추가된 것: ComboBox/ListBox `AddItem`/`RemoveItem`/`ListCount`/`List(i)`/`Text`/`Click`, TextBox `MultiLine`/`MaxLength`/`PasswordChar`/`SelStart`/`SelLength`/`SelText`/`Locked`, CommandButton `Default`/`Cancel`, CheckBox/OptionButton `Value`, Timer `Interval` 수정, ScrollBar `Min`/`Max`/`SmallChange`/`LargeChange`, Frame 실행 중 `Caption`, 메뉴 `Click` 및 실행 중 `Caption`/`Enabled`/`Checked`/`Visible`, PictureBox `Picture`/`LoadPicture`/`AutoSize`/`Cls`/`Line`/`Circle`/`PSet`/`Point`, `RGB()`, DataGrid `DataSource`/`Row`/`Col`/`Text`/`AddItem`/`RemoveItem`/`Clear`/`Refresh`/`Click` (`MSDataGridLib.DataGrid` 이름도 지원)
- M4에서 추가된 것: .NET 다리 v0.1 — `DotNet.Call` (정적 메서드 호출, `Declare` 대체), `DotNet.New`/`DotNet.Invoke` (.NET 객체 생성·호출, `list.Add "x"`처럼 직접 사용 가능), `DotNet.JsonSerialize`/`JsonDeserialize`, `DotNet.HttpGet`. 쓸 수 있는 범위는 `System.*`로 제한하고, .NET 오류는 VB6 `Err` 번호로 바꿔서 넘깁니다 (없는 파일 53번, HTTP 실패 440번)
- M5에서 추가된 것: 회귀 코퍼스 샘플 10개 (`examples/` — 계산기, 메모장, 할 일 목록, 시계, 파일 복사, JSON 읽기, HTTP GET, 배열 정렬, `On Error` 샘플, 폼 이동), 릴리스 노트 `RELEASE-v0.1.md`
- M6 1단계에서 추가된 것: `Event`/`RaiseEvent`/`WithEvents` (같은 모듈 안에서), `Attribute` 문, 모듈 수준 `Public`/`Private` 변수, `Call <일반 Sub>()`, 변수 파일 번호 (`Open ... As #f`)
- M6 2단계에서 추가된 것: 클래스 모듈 (`Dim x As New MyClass`, `Set x = New MyClass`, `Class_Initialize`), 인스턴스 멤버 (`obj.Prop` 읽기/쓰기, `obj.Method()` 호출, `Me`, `With`/`With New`, `Is`/`Is Nothing`), `Implements` (인터페이스 타입 변수로 디스패치), 진짜 인스턴스에서 나는 이벤트 (`Dim WithEvents x As MyClass`)
- M6 3단계에서 추가된 것: .NET 다리 확장 — `ref`/`out` 인자 (새 문법 없이, `DotNet.Call("System.Int32", "TryParse", "42", x)`처럼 VB6 `ByRef`로 값이 되돌아옴), 제네릭 메서드 (`DotNet.CallGeneric`, 예: `DotNet.CallGeneric("System.Linq.Enumerable", "ToArray", "System.String", list)`), `DotNet.HttpPost` (문자열 본문을 POST하고 응답을 받음, 오류는 `Err` 440번)

## 기능

- Visual Designer
- Save and load projects in VB6-compatible format
- Run projects
- VB6 language support (limited)

## 빌드 (Windows, Visual Studio 2026 Community)

.NET 10 SDK가 필요합니다. Visual Studio 2026 Community를 설치하세요.

```
dotnet build AvaloniaVisualBasic.Desktop/AvaloniaVisualBasic.Desktop.csproj
dotnet test AvaloniaVisualBasic.Runtime.Tests/AvaloniaVisualBasic.Runtime.Tests.csproj
```

퍼블리시 (출력 폴더는 먼저 비우세요 — publish는 오래된 파일을 지우지 않습니다):

```
dotnet publish AvaloniaVisualBasic.Desktop -f net10.0 -o bin/
dotnet publish AvaloniaVisualBasic.Standalone -f net10.0 -r win-x64 -o bin/standalone/
```

Windows 전용 솔루션으로 빌드할 수도 있습니다: `AvaloniaVisualBasic.Windows.sln`

**Standalone은 AOT 기본값으로 퍼블리시하세요.** `-p:PublishAot=false`를 붙이지 마세요. M7 1단계에서 .NET 다리의 트리밍 문제를 해결해서 AOT 네이티브 exe가 만들어집니다 (Linux 측정 exe 35MB). 루트 디스크립터(`AvaloniaVisualBasic.Standalone/ILLink.Descriptors.xml`)에 없는 `System.*` 타입은 트리밍으로 사라져 다리에서 `Err` 429가 날 수 있는데, Make Project 때 IDE가 코드에서 타입 이름을 찾아 디스크립터에 자동으로 추가하고 Standalone을 다시 퍼블리시하므로 직접 고칠 필요가 없습니다.

ANTLR 관련: 파서 생성 파일 6개가 `AvaloniaVisualBasic.Runtime/Interpreter/Grammar/Generated/`에 저장소에 포함되어 있고, `Antlr4BuildTasks`는 제거했습니다. 그래서 빌드에 Java나 ANTLR jar가 필요 없습니다. `VB6.g4`를 바꾸면 Linux에서 다시 생성해 `Generated/`에 넣어 주세요.

## 다음 단계

- Windows v0.1 릴리스 검증: Windows + VS 2026에서 빌드, 테스트 522/522, `win-x64` 퍼블리시(Desktop + Standalone AOT), 목록에 없는 타입을 쓰는 프로젝트로 Make해 IDE 자동 추가·재퍼블리시 확인, 샘플 10개 IDE에서 직접 실행 (특히 타이머 틱, 실제 HTTP, 폼 이동), 릴리스 zip 만들기
- 남은 작은 제한: `/` 0 나누기가 `Infinity`를 돌려줌 (VB6은 `Err` 11번), 코드에서 `Form.Show`/`Unload` 미구현, `If Check1.Value Then` 형태

## 출처와 권리

- 원본: AvaloniaVisualBasic6 (MIT)
- Visual Basic 이름, 아이콘, 그래픽 권리는 Microsoft Corporation에 있습니다.
- Thanks to Avalonia, Dock by Wiesław Šoltés, Font by lou (fontstruct.com)
