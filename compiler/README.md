# VB7 컴파일러 (로드맵 1단계: 언어 코어)

VB6 소스를 C#으로 생성하고 Roslyn으로 컴파일해, 프레임워크 종속
작은 dll을 만드는 커맨드 라인 컴파일러다. 전체 계획은
`../VB7-ROADMAP.md`, 설계 배경은 `../VB7-COMPILER-DESIGN.md` 참조.

## 구조

```
src/VB7.Runtime/        런타임 라이브러리 (내장 함수, VB6 의미, 배열)
src/VB7.Compiler.Core/  파서(기존 ANTLR 재사용) → AST → 의미 분석/코드 생성 → Roslyn
src/vb7c/               커맨드 라인 도구
tests/VB7.Conformance/  적합성 하네스 (VB6 조각 컴파일·실행·대조)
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
```

생성된 C#(`Hello.cs`)이 출력 폴더에 남는다. 읽을 수 있는 코드가
나오는지 직접 확인할 수 있다.

## 적합성 검사 (1단계 합격 기준)

```bash
./run-conformance.sh
```

대표 케이스 38개를 컴파일·실행해 기대 출력과 대조하고 통과 수를
출력한다. 실패하면 목록과 함께 0이 아닌 종료 코드로 끝난다.

## 1단계 범위

포함: `Dim`과 타입(Integer/Long/String/Double/Boolean/Date/
Variant), 대입과 변환, 연산자, `If/Select/For/Do/While`,
`Sub/Function`(`ByVal/ByRef/Optional/ParamArray`), 배열
(`Dim/ReDim/UBound/LBound`, 2차원, 하한 지정), `Const`, `Enum`,
`Type`(UDT), 내장 함수(문자열/변환/수학/날짜), 콘솔용
`MsgBox/InputBox` 스텁, `Debug.Print`.

제외(뒤 단계): `On Error/Resume`, 파일 입출력, 클래스/`Implements`,
폼/컨트롤, `DotNet.Call` 직접 호출 생성. 범위 밖 문장은 조용히
틀리게 생성하지 않고 컴파일 오류를 낸다.
