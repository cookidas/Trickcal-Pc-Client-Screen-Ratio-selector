# 트릭컬 PC 클라이언트 화면 비율 런처 (Trickcal PC Client Screen Ratio Selector)

Google Play Games for PC에서 **《트릭컬: 리바이브》** 실행 시, 모니터의 화면 비율(예: 21:9 울트라와이드)에 게임 창 비율이 고정되는 문제를 해결하기 위한 경량 Windows 런처입니다.

게임이나 Google Play Games 프로세스를 변조·후킹하지 않고 **Windows 표준 디스플레이 API**만을 사용해, 게임 실행 순간에만 임시로 해상도를 전환한 뒤 가상 디스플레이 생성이 완료되면 원래 해상도와 주사율로 자동 복구합니다.

---

## 주요 기능

- **화면 비율 프리셋 (2×4 격자)**
  - 연결된 모니터가 지원하는 해상도를 자동 탐색해 대표 비율 프리셋(`21:9`, `16:9`, `5:3`, `16:10`, `25:16`, `3:2`, `4:3`, `5:4` 등)을 한눈에 선택할 수 있습니다.
  - 프리셋 카드 클릭으로 선택, **더블클릭으로 즉시 실행**할 수 있습니다.
- **주사율 유지 & 자동 해상도 복구**
  - 기존 모니터의 주사율(예: 165Hz)을 유지한 채 임시 해상도로 전환하며, `%LOCALAPPDATA%\Google\Play Games\Logs\Service.log`에서 Android 가상 디스플레이 생성 및 창 표시를 자동 감지한 뒤 원래 해상도·주사율로 안전하게 복구합니다.
  - 실행 중 취소 버튼 클릭, 창 닫기, 비정상 종료 시에도 원래 해상도로 자동 복구되도록 안전장치를 포함합니다.
- **바로가기 URI 직접 실행**
  - 기본값으로 `googleplaygames://launch/?id=com.epidgames.trickcalrevive`를 호출해 Google Play Games 메인 앱을 거치지 않고 바로 게임을 실행합니다.
  - 고급 설정에서 URI를 바꾸면 다른 Google Play Games 타이틀에도 동일하게 활용할 수 있습니다.
- **단일 실행 파일 (별도 런타임 설치 불필요)**
  - `.NET Framework 4.8` 기반으로 빌드되어 Windows 10(1903 이상) · Windows 11에서 추가 패키지나 라이브러리 설치 없이 `.exe` 파일 하나로 바로 실행됩니다.

---

## 동작 원리

Google Play Games for PC의 `Service.exe`는 게임 세션을 시작할 때 대상 모니터의 해상도를 읽어 Android 가상 디스플레이 크기(`displaySize`)와 선택 가능 해상도(`availableDisplaySizes`)를 해당 비율로 고정합니다.

1. 런처가 현재 모니터의 원본 해상도와 주사율을 저장합니다.
2. 선택한 비율/해상도로 임시 전환합니다(`ChangeDisplaySettingsEx`, `CDS_FULLSCREEN`).
3. 바로가기 URI(`googleplaygames://launch/?id=com.epidgames.trickcalrevive`)를 실행합니다.
4. `Service.log`에서 가상 디스플레이 생성(`adding android display`) 및 창 표시를 감지하면 짧은 안정화 대기 후 원본 해상도로 자동 복구합니다.

---

## 사용 방법

### 1. 실행
1. 이미 실행 중인 트릭컬 게임 창이 있다면 먼저 종료합니다. *(실행 중인 세션에는 새 비율이 적용되지 않습니다.)*
2. `GpgRatioLauncher.exe`를 실행합니다.
3. 원하는 비율 프리셋 또는 전체 지원 해상도를 선택한 뒤 **게임 실행** 버튼을 클릭합니다.
4. 게임 창이 생성되면 모니터 해상도가 자동으로 원래 설정으로 복구됩니다.

### 2. 원하는 비율이 목록에 없을 때 (사용자 정의 해상도)
모니터 기본 목록에 없는 비율이나 더 높은 해상도(예: `2160×1440` 3:2, `2304×1440` 16:10, `1440×1440` 1:1 등)를 쓰고 싶다면:
1. **NVIDIA 제어판 → 디스플레이 → 해상도 변경 → 사용자 정의 → 사용자 정의 해상도 만들기**에서 원하는 해상도를 추가합니다.
2. 런처에서 **새로고침** 버튼을 누르면 목록과 프리셋에 자동 반영됩니다.

### 3. 커맨드라인 옵션 (바탕화면 바로가기용)
특정 비율로 바로 실행하는 Windows 바로가기를 만들고 싶다면 아래 옵션을 사용할 수 있습니다.

```text
GpgRatioLauncher.exe --width 2560 --height 1440 --auto-exit
```

| 옵션 | 설명 |
| --- | --- |
| `--width <px>`, `-w <px>` | 실행할 가로 해상도 지정 (자동 실행) |
| `--height <px>`, `-h <px>` | 실행할 세로 해상도 지정 (자동 실행) |
| `--uri <URI>`, `-u <URI>` | 실행할 Google Play Games 바로가기 URI 지정 |
| `--launch` | 저장된 마지막 해상도로 즉시 자동 실행 |
| `--auto-exit` | 실행 및 해상도 복구 완료 후 런처 자동 종료 |

---

## 소스에서 빌드하기

### 요구 사항
- Windows 10 / 11 (x64)
- .NET SDK (8.0 이상 권장; `Microsoft.NETFramework.ReferenceAssemblies.net48` 패키지 자동 복원)

### 빌드 명령
```powershell
dotnet build -c Release -p:DebugType=none -p:DebugSymbols=false -o dist
```

빌드가 완료되면 `dist\GpgRatioLauncher.exe` 단일 실행 파일이 생성됩니다.

---

## 프로젝트 구조

```text
├── GpgRatioLauncher.csproj   # .NET Framework 4.8 WPF 프로젝트 설정
├── app.manifest              # PerMonitorV2 DPI 인식 매니페스트
├── app.ico                   # 실행 파일 및 창 아이콘
├── App.xaml / App.xaml.cs    # 앱 테마 리소스, CLI 파서, 비정상 종료 복구 훅
├── MainWindow.xaml(.cs)      # 메인 UI (프리셋 격자, 해상도 선택, 고급 설정, 로그)
├── DisplayManager.cs         # Win32 디스플레이 모드 조회·임시 전환·복구 및 비율 분류
├── GameLauncherService.cs    # 바로가기 URI 실행 및 Service.log 실시간 감시
└── LauncherSettings.cs       # settings.json 설정 저장/불러오기
```

---

## 안내 및 주의사항

- 본 도구는 Google Play Games 클라이언트나 게임 파일·메모리를 수정하지 않는 외부 런처입니다.
- 해상도 전환 순간 몇 초간 화면이 깜빡일 수 있으며, 대기 중 문제가 생기면 **즉시 원래 해상도로 복구** 버튼으로 언제든 원복할 수 있습니다.
- 본 프로젝트는 비공식 팬 유틸리티이며, 《트릭컬: 리바이브》(EPIDGames) 및 Google Play Games와 무관합니다.
