using Dock.Model.Mvvm.Controls;

namespace AvaloniaVisualBasic.Utils;

// VB7 M1 메모: Dock 11.3부터 Tool(DockBase)에 공개 IsActive 프로퍼티가 생겼다.
// 예전처럼 [Notify] private bool isActive 필드로 직접 만들면
// PropertyChanged.SourceGenerator가 IsActive 프로퍼티를 중복 생성하려 해서
// INPC003 오류가 난다. 기본 클래스 프로퍼티를 그대로 쓴다.
public partial class EditorToolBase : Tool
{
}
