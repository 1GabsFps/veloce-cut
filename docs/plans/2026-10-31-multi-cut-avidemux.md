# Plano de Implementação — Múltiplos Cortes Estilo Avidemux no VELOCE

> **Objetivo:** Permitir que o usuário realize múltiplos cortes sequenciais não-destrutivos (`[A, B]` -> `Delete`) na timeline de gameplay, emendando os segmentos restantes em tempo real com precisão de frame no player e exportando um único vídeo unificado com motion blur.

**Arquitetura:** Máquina de estados desacoplada na `TimelineManager` com tempos virtuais mapeados para segmentos do arquivo original, controle assíncrono baseado em eventos nativos do libmpv para eliminar pulos de clock na recarga de EDL, e renderização de emendas visuais (*seam ticks*) na timeline do WPF. Na renderização, decodificação exata e concatenação via `-filter_complex` em comando único de FFmpeg (sem `-c copy`).

**Stack:** C# / .NET 8, WPF (Fluent Design), libmpv (C API D3D11 / EDL Protocol / Events), FFmpeg filter_complex concat pipeline.

---

## 📐 1. Diagnóstico e Causas Raiz dos Problemas Anteriores

| Problema Anterior | Causa Raiz Técnica | Solução Arquitetural |
| :--- | :--- | :--- |
| **Pulo para 00:00 pós-corte** | `loadfile edl://...` no libmpv é assíncrono. O timer de 50ms do WPF lia `time-pos` durante o reload (retornava 0) e sobrescrevia `CurrentTime`. | Trava de guarda `_isReloadingEdl` liberada exclusivamente via eventos nativos (`MPV_EVENT_PLAYBACK_RESTART` / `MPV_EVENT_FILE_LOADED`) ou validação de tempo lido $\ge 0$ próximo do seek alvo. |
| **Vídeo inteiro ficava selecionado** | Ao deletar, o código fazia `MarkerA = 0` e `MarkerB = RemainingDuration`, tornando todo o vídeo azul novamente. | Estado explícito `HasActiveSelection = false`. Pós-corte, a seleção é desativada até nova tecla `A` ou `B`. |
| **Cortes de ponta trabalhosos** | Precisava marcar `A` no início (00:00) manualmente para poder cortar até `B`. | **Atalhos rápidos:** Pressionar apenas `B` sem seleção marca `[00:00 -> t]`; pressionar apenas `A` sem seleção marca `[t -> Fim]`. |
| **Desorientação na timeline** | A barra encolhia sem deixar rastro visual de onde os cortes aconteceram. | Renderização de pequenas marcas verticais (*seam lines*) na timeline indicando onde existem costuras entre segmentos contíguos. |
| **Inversão de Marcadores** | Definir `B` antes de `A` causava reset ou intervalo inválido. | Normalização automática `min(A, B)` e `max(A, B)` com suporte a ajuste livre de qualquer um dos marcadores a qualquer momento. |
| **Congelamento/Descompasso no Render** | O uso de `-c copy` força corte no keyframe (I-frame), quebrando microssegundos e gerando congelamentos nas emendas. | **Proibido `-c copy`:** Múltiplos inputs `-ss -to -i` em comando único de FFmpeg unidos via `-filter_complex concat=n=N:v=1:a=1` com recodificação de alta qualidade. |

---

## 🗂️ 2. Estrutura de Arquivos Envolvidos

```text
src/
├── Veloce.Core/
│   ├── Models/
│   │   ├── TimeRange.cs                   # Estrutura imutável de intervalo [Start, End]
│   │   └── TimelineCutSeam.cs             # Modelo de ponto de costura visual na timeline
│   └── Services/
│       ├── TimelineManager.cs             # Gerenciamento de segmentos, atalhos de ponta, EDL e undo
│       └── RenderPipelineService.cs       # Pipeline FFmpeg filter_complex concat sem -c copy
└── Veloce.App/
    ├── Services/
    │   └── MpvVideoPlayerService.cs       # Player libmpv com sincronização por eventos de playback
    ├── ViewModels/
    │   └── MainViewModel.cs               # Bindings de estado, CutCount via UndoStack e atalhos
    └── Views/
        ├── MainWindow.xaml                # Canvas da timeline com camada de emendas (seams)
        └── MainWindow.xaml.cs             # Desenho visual das marcas de corte e scrub
```

---

## 📋 3. Tarefas de Implementação

### Tarefa 1: Refatoração do Modelo de Estado na `TimelineManager` (Core)
- **Arquivos:** `src/Veloce.Core/Services/TimelineManager.cs`, `src/Veloce.Core/Models/TimelineCutSeam.cs`
- **Responsabilidades:**
  - Adicionar flag `HasActiveSelection` (inicia `false`).
  - **Atalhos Rápidos de Ponta:**
    - Se `HasActiveSelection == false` e o usuário pressionar `B`:
      - `MarkerA = TimeSpan.Zero;`
      - `MarkerB = Clamp(virtualTime, TimeSpan.Zero, RemainingDuration);`
      - `HasActiveSelection = true;`
    - Se `HasActiveSelection == false` e o usuário pressionar `A`:
      - `MarkerA = Clamp(virtualTime, TimeSpan.Zero, RemainingDuration);`
      - `MarkerB = RemainingDuration;`
      - `HasActiveSelection = true;`
    - Se `HasActiveSelection == true`:
      - Pressionar `A` atualiza `MarkerA = t`.
      - Pressionar `B` atualiza `MarkerB = t`.
  - `ClearSelection()`: `HasActiveSelection = false`.
  - `DeleteSelection()`:
    1. Se `!HasActiveSelection` ou `selEnd <= selStart`, retorna `false`.
    2. Recorta o intervalo dos segmentos atuais e salva snapshot na pilha `_undoStack`.
    3. Reseta `HasActiveSelection = false` (sem seleção ativa após o corte).
    4. Retorna o `cutPoint` exato para reposicionar o playhead na costura.
  - Expor `int CutCount => _undoStack.Count;` (representa o total de operações de corte realizadas).
  - Expor `IReadOnlyList<TimeSpan> GetVirtualSeamPoints()`: calcula os pontos exatos na timeline virtual onde ocorreram emendas entre segmentos contíguos (`Segments.Count - 1` marcas).

---

### Tarefa 2: Sincronização Baseada em Eventos no `MpvVideoPlayerService` (App)
- **Arquivos:** `src/Veloce.App/Services/MpvVideoPlayerService.cs`
- **Responsabilidades:**
  - Adicionar variável atômica `private volatile bool _isReloadingEdl = false;` e `private TimeSpan _pendingSeekTarget = TimeSpan.Zero;`.
  - Em `ApplyEdl(string edlUri, TimeSpan targetSeekTime)`:
    - Ativar `_isReloadingEdl = true`.
    - Armazenar `_pendingSeekTarget = targetSeekTime`.
    - Executar `loadfile` passando atomicamente `start=<targetSeekTime>`.
  - **Sem Delay Mágico:**
    - Monitorar o loop de eventos nativos do libmpv (`mpv_wait_event`):
      - Ao receber `MPV_EVENT_PLAYBACK_RESTART` ou `MPV_EVENT_FILE_LOADED`: desativar `_isReloadingEdl = false` imediatamente.
    - No polling do timer:
      - Se `_isReloadingEdl == true`: consultar `time-pos`. Se `time-pos >= 0` e estiver próximo de `_pendingSeekTarget` (diferença $\le 0.3s$), liberar `_isReloadingEdl = false`.
      - Manter um timeout de segurança de 600ms apenas como fallback caso o driver gráfico não envie o evento.

---

### Tarefa 3: Atualização do `MainViewModel` e Contadores Confiáveis (App)
- **Arquivos:** `src/Veloce.App/ViewModels/MainViewModel.cs`
- **Responsabilidades:**
  - Expor `HasActiveSelection` para a UI habilitar/desabilitar a faixa azul de seleção e o botão "Recortar (Del)".
  - Vincular `CutCount` rigorosamente ao `_timelineManager.CutCount` (baseado no `_undoStack.Count`), garantindo contagem precisa mesmo quando o corte for no início ou no fim do clipe:
    - `CutCount`: número total de operações de corte realizadas.
    - `SeamCount`: número de costuras internas (`Segments.Count - 1`).
    - `OriginalDurationText`: tempo original (ex: `00:30.000`).
    - `RemainingDurationText`: tempo atual pós-cortes (ex: `00:21.400`).
    - `DurationDiffText`: tempo economizado (ex: `-8.6s`).
  - Atualizar o método `Undo()` para restaurar o estado da `_undoStack`, desativando a seleção ativa e sincronizando o EDL sem pulos.

---

### Tarefa 4: Visualização das Emendas e Faixa de Seleção no XAML (Views)
- **Arquivos:** `src/Veloce.App/Views/MainWindow.xaml`, `src/Veloce.App/Views/MainWindow.xaml.cs`
- **Responsabilidades:**
  - Adicionar um `Canvas x:Name="SeamMarkersCanvas"` sobre a barra de progresso da timeline.
  - Em `UpdateTimelineVisuals()`:
    - Se `!_viewModel.HasActiveSelection`: ocultar completamente a faixa azul (`SelectionHighlightBorder.Visibility = Collapsed`).
    - Se `_viewModel.HasActiveSelection`: exibir a faixa azul translúcida exatamente entre `MarkerA` e `MarkerB`.
    - Para cada ponto em `GetVirtualSeamPoints()`, renderizar uma linha vertical sutil de 2px (cor âmbar/ciano `#F59E0B` / `#38BDF8`) indicando visualmente as costuras entre trechos.
  - Atalhos de teclado no `MainWindow.xaml.cs`:
    - Tecla `A`: invoca `SetMarkerA(CurrentTime)`.
    - Tecla `B`: invoca `SetMarkerB(CurrentTime)`.
    - Tecla `Delete`: invoca `DeleteSelection()`.
    - Tecla `Ctrl+Z`: invoca `Undo()`.

---

### Tarefa 5: Concatenação Exata no FFmpeg via `-filter_complex` (CRÍTICO)
- **Arquivos:** `src/Veloce.Core/Services/RenderPipelineService.cs`
- **Diretriz Absoluta:** **É ESTRITAMENTE PROIBIDO o uso de `-c copy`** em cortes frame-accurate. O stream copy força cortes no keyframe (I-frame) mais próximo, destruindo a precisão de microssegundos (`F6`) e provocando congelamento de vídeo e estalos de áudio nas emendas.
- **Implementação do Comando Único de Concatenação:**
  - Se a timeline possui múltiplos segmentos ($N \ge 2$), o pipeline deve construir um único comando FFmpeg passando todos os segmentos como inputs com fast-seek de entrada:
    ```bash
    ffmpeg.exe -y \
      -ss {seg0.Start.TotalSeconds:F6} -to {seg0.End.TotalSeconds:F6} -i "{input}" \
      -ss {seg1.Start.TotalSeconds:F6} -to {seg1.End.TotalSeconds:F6} -i "{input}" \
      ... \
      -filter_complex "[0:v][0:a][1:v][1:a]...concat=n={N}:v=1:a=1[outv][outa]" \
      -map "[outv]" -map "[outa]" \
      -c:v libx264 -crf 12 -preset fast -c:a aac -b:a 320k \
      "{tempPreCutVideo.mp4}"
    ```
  - Quando a opção de mixagem de faixas estiver ativa, o filtro `amix` é combinado na mesma cadeia do `filter_complex`.
  - O vídeo intermediário único (`tempPreCutVideo.mp4`) é gerado com quadros perfeitos e entregue diretamente ao `blur-cli.exe`.
  - Ao término da renderização (ou cancelamento via `CancellationToken`), o arquivo intermediário temporário é limpo atômica e imediatamente.

---

## 🧪 4. Critérios de Sucesso e Verificação

1. **Corte Rápido de Início (Apenas B):** Abrir vídeo de 30s, navegar até `00:04.200`, pressionar apenas `B` + `Delete` -> O trecho inicial `[00:00 -> 04.200]` é removido; timeline passa para `25.8s`; `HasActiveSelection` volta a `false`; `CutCount = 1`; `SeamCount = 0` (corte de ponta não cria costura interna).
2. **Corte Rápido de Fim (Apenas A):** Navegar até `00:20.000`, pressionar apenas `A` + `Delete` -> O trecho final `[20.000 -> 25.800]` é removido; timeline passa para `20.0s`; `CutCount = 2`; `SeamCount = 0`.
3. **Corte Central (A + B):** Marcar `A` em `00:05.000` e `B` em `00:08.000` e pressionar `Delete` -> Trecho central de 3s removido; timeline passa para `17.0s`; `CutCount = 3`; `SeamCount = 1`; surge 1 linha vertical na timeline no ponto `00:05.000`.
4. **Zero Pulso para 00:00:** Em nenhum dos cortes o playhead salta para o início do vídeo; o player retoma a reprodução exatamente na emenda sem travamentos ou delays perceptíveis.
5. **Renderização Impecável:** O vídeo final exportado possui 17.0s exatos, sem congelamento de quadros nas emendas, com sincronia labial/áudio perfeita e motion blur aplicado uniformemente.
