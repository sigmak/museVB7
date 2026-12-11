# museVB7

vb6 문법에 .net을 지원되는 IDE 툴

VB6 문법과 폼 모델을 유지하면서 .NET 10 위에서 동작하는 VB6 호환 IDE입니다. VB.NET이 아닙니다.

원본은 [BAndysc/AvaloniaVisualBasic6](https://github.com/BAndysc/AvaloniaVisualBasic6)입니다. C#과 Avalonia로 만든 클래식 VB6 IDE와 언어의 재현이며, 이 저장소는 그 포크를 .NET 10으로 옮긴 VB7 프로토타입입니다.

## 현재 상태 (M1 완료)

- .NET 10 단일 타깃 (`net10.0`)
- Avalonia 11.3.13, Classic.Avalonia 11.3.0.3, Dock 11.3.0.12, CommunityToolkit.Mvvm 8.4.0
- 빌드: 경고 0개, 오류 0개
- 테스트: 163/163 통과 (net10.0)
- Desktop / Standalone(AOT) 퍼블리시 및 스모크 테스트 통과
- 브랜치: `main`과 `vb7/net10`이 같은 커밋(`6c3c177`)을 가리킵니다.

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

퍼블리시:

```
dotnet publish AvaloniaVisualBasic.Desktop -f net10.0 -o bin/
dotnet publish AvaloniaVisualBasic.Standalone -f net10.0 -o bin/standalone/
```

ANTLR 빌드 오류가 나면 Java를 수동으로 설치하세요. 자세한 내용은 `workspace/vb7/BUILD-LOG.md`와 `VB7-FORK-PLAN.md`를 참고하세요.

## 다음 단계 (M2)

- 언어 P0 완성, 내장 함수 추가
- .NET 연동 다리 (`DotNet.Call` 등)

## 출처와 권리

- 원본: [AvaloniaVisualBasic6](https://github.com/BAndysc/AvaloniaVisualBasic6) (MIT)
- Visual Basic 이름, 아이콘, 그래픽 권리는 Microsoft Corporation에 있습니다.
- Thanks to [Avalonia](https://github.com/AvaloniaUI/Avalonia), [Dock by Wiesław Šoltés](https://github.com/wieslawsoltes/Dock), [Font by lou](http://fontstruct.com/fontstruct/show/1384746/ms-sans-serif)
