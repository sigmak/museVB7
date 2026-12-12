# VB7 컴파일러 (로드맵 2단계: 컴파일러 완성)

VB6 소스를 C#으로 생성하고 Roslyn으로 컴파일해, 프레임워크 종속
작은 dll을 만드는 커맨드 라인 컴파일러다. 전체 계획은
`../VB7-ROADMAP.md`, 설계 배경은 `../VB7-COMPILER-DESIGN.md` 참조.

## 구조

```
src/VB7.Runtime/        런타임 라이브러리 (내장 함수, Err, 파일 입출력,
                        DotNet 폴백/JSON/HTTP, 헤드리스 컨트롤 스텁)
src/VB7.Compiler.Core/  파서(기존 ANTLR 재사용) → AST → 의미 분석/코드 생성 → Roslyn
src/vb7c/               커맨드 라인 도구 (.bas/.cls/.frm/.vbp)
tests/VB7.Conformance/  적합성 하네스 (VB6 조각 컴파일·실행·대조)
tests/VB7.Samples/      샘플 10개 프로젝트 컴파일·동작 하네스
samples/Hello.bas       샘플
```

기존 인터프리터 포크(`../fork/`)는 건드리지 않는다. 파서만 링크
참조로 재사용하고, 그 테스트 522개가 행동 명세다.

## 사용법

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet build VB7.slnx -c Release
dotnet src/vb7c/bin/Release/net10.0/vb7c.dll samples/Hello.bas /tmp/vb7out
dotnet /tmp/vb7out/Hello.dll
# 프로젝트 단위:
dotnet src/vb7c/bin/Release/net10.0/vb7c.dll ../fork/examples/01-Calculator/Calculator.vbp /tmp/vb7out
```

생성된 C#이 출력 폴더에 남는다. 읽을 수 있는 코드가 나오는지
직접 확인할 수 있다.

## 합격 검사 (2단계)

```bash
./run-conformance.sh
```

- 적합성 108/108 (1단계 38 + 2단계 70: 오류 처리, 파일 입출력,
  클래스/Implements/이벤트, DotNet 직접 호출, 내장 함수 확대).
- 샘플 10/10: `fork/examples/`의 프로젝트가 전부 `.vbp` 단위로
  컴파일되고, 폼 코드는 헤드리스 컨트롤 스텁 위에서 동작까지
  검증된다 (계산기 12+30=42, 정렬, JSON, 로컬 HTTP, 폼 이동 등).
- 크기: 샘플 dll 3,584–4,608 bytes, `VB7.Runtime.dll` 50,176 bytes,
  프레임워크 종속. 인터프리터 AOT exe 35MB와 비교하면 0.2% 수준.

## 2단계 범위

1단계 언어 코어에 더해:

- **오류 처리**: `On Error GoTo label / Resume Next / GoTo 0 / GoTo -1`,
  `Resume / Resume Next / Resume label`, `Err.Number/Description/
  Source/Clear/Raise`, `Error` 문. 프로시저 단위 상태 머신으로
  생성하며, 인터프리터와 같은 최상위 문장 단위다 (루프 안
  `Resume Next`는 문장 단위로 더 정확하다). VB6 오류 번호
  (0으로 나누기 11, 파일 없음 53, 첨자 범위 9 등)를 유지한다.
  `/` 0 나누기는 인터프리터의 Infinity와 달리 VB6대로 오류 11이다.
- **파일 입출력**: `Open For Input/Output/Append`, `Print #`
  (14열 존, `Tab/Spc`), `Write #`, `Input #`, `Line Input #`,
  `Close/Reset`, `EOF`, `FreeFile`, 변수 파일 번호. UTF-8 텍스트만.
  Binary/Random은 오류 54, `Put/Get/Seek/Lock`은 미지원.
- **클래스**: `.cls` 모듈, `Dim As New`, `Set x = New C`,
  `Class_Initialize`, 인스턴스 필드/메서드, `Property Get/Let/Set`
  (인덱스 속성 포함), `Implements`(인터페이스 클래스 → C#
  인터페이스 생성, 누락 멤버는 컴파일 오류), `Event/RaiseEvent/
  WithEvents`(ByRef 이벤트 인자 포함), `Me`, `Is Nothing`,
  `TypeOf ... Is`.
- **DotNet 직접 호출**: `DotNet.Call/New/Invoke/CallGeneric`의
  타입/멤버 이름이 문자열 리터럴이면 컴파일 시점에 직접 C#
  호출로 생성한다 (리플렉션 없음, trim 디스크립터 불필요).
  `ref/out` 인자는 임시 변수 + 쓰기 되돌림으로 처리한다
  (`DotNet.Call("System.Int32", "TryParse", "42", x)`).
  `JsonSerialize/JsonDeserialize`(목록은 VB6 배열로 반환),
  `HttpGet/HttpPost`(동기). 변수로 조립한 이름은 런타임 리플렉션
  폴백으로 가고, 잘못된 리터럴 타입/메서드는 컴파일 오류다.
  허용 목록은 `System.*`만.
- **프로젝트 단위**: `.vbp`의 `Form/Module/Class`를 한 dll로
  컴파일한다. 폼 코드는 헤드리스 `VBControl` 스텁
  (Text/Caption/AddItem/ListIndex 등) 위에서 컴파일·실행되며,
  진짜 WinForms 폼과 디자이너는 3단계다.
- 그 외: `With...End With`(UDT 되돌림 포함), `While...Wend`,
  `Erase`, `Like`, `Option Compare Text/Binary`, `Randomize`,
  `GoTo`, `Attribute` 문 무시, 모듈 수준 `Public/Private` 변수.

## 알려진 제한

- `Format`은 부분집합, `Len`은 저장 크기 의미, `CLng`은 Int32
  범위, `DateDiff`의 `w/ww`는 전체 주 단위 (인터프리터와 동일).
- 배열은 2차원까지. UDT 필드는 스칼라만. 이름 있는 인자 미지원.
- `Class_Terminate`는 자동 호출되지 않는다. `Dim As New`는 즉시
  생성한다 (인터프리터와 동일).
- 본문에서 대입되지 않는 `ByRef` 매개변수는 C# `ByVal`이 된다
  (호출자가 식/속성을 넘길 수 있게). 대입되는 `ByRef` 매개변수를
  식으로 넘기면서 다른 `ByRef` 변수도 함께 넘기는 혼합 호출은
  생성 C# 컴파일 오류가 된다.
- 중첩된 식 안의 `ref/out` .NET 호출은 쓰기 되돌림 없이 버려진다.
  문장/대입 위치에서는 되돌림이 된다.
- 표준 모듈의 `Dim` 필드는 샘플/인터프리터 동작에 맞춰 공개로
  생성된다.
- 범위 밖 문장은 조용히 틀리게 생성하지 않고 컴파일 오류를 낸다.
