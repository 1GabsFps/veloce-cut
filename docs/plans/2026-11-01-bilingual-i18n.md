# Plano de Implementação — Internacionalização (i18n) Bilíngue (PT-BR / EN-US)

> **Objetivo:** Adicionar suporte completo e nativo a dois idiomas (Inglês e Português do Brasil) no repositório GitHub (`README.md` e `README.pt-BR.md`) e no aplicativo desktop VELOCE com detecção automática do idioma do Windows e alternador dinâmico em tempo real na interface sem necessidade de reiniciar o programa.

**Arquitetura:** `LocalizationService` reativo com `INotifyPropertyChanged` notificando todas as propriedades em runtime (`OnPropertyChanged(string.Empty)`), persistência de preferência em `settings.json`, e documentação espelho no GitHub com cabeçalhos de alternância de idioma.

**Stack:** C# / .NET 8, WPF (DataBinding dinâmico), GitHub Flavored Markdown.

---

## 🗂️ 1. Estrutura de Arquivos

```text
veloce/
├── README.md                                    # Vitrine global em Inglês (EN-US)
├── README.pt-BR.md                              # Documentação completa em Português (PT-BR)
├── src/
│   ├── Veloce.Core/
│   │   ├── Models/
│   │   │   └── UserSettings.cs                  # Campo `Language` ("auto", "pt-BR", "en-US")
│   │   └── Services/
│   │       └── LocalizationService.cs           # Catálogo fortemente tipado PT-BR/EN-US reativo
│   └── Veloce.App/
│       ├── ViewModels/
│       │   └── MainViewModel.cs                 # Exposição do `Loc`, comando de alternar idioma
│       └── Views/
│           ├── MainWindow.xaml                  # Bindings de internacionalização e botão seletor [🌐 PT/EN]
│           ├── MainWindow.xaml.cs               # Atualização de tooltips dinâmicos
│           ├── PresetEditorWindow.xaml          # Tradução de labels, sliders e botões
│           └── PresetEditorWindow.xaml.cs       # Atualização de títulos de diálogo e erros
```

---

## 📋 2. Tarefas de Implementação

### Tarefa 1: Criação da Documentação Bilíngue no GitHub
- **Arquivos:** `README.pt-BR.md`, `README.md`
- **Responsabilidades:**
  - Preservar o README atual em português como `README.pt-BR.md`.
  - Traduzir o `README.md` principal para inglês técnico de alto padrão (termos de vídeo, arquitetura, atalhos, badges).
  - Incluir seletor de idiomas no topo de ambos os arquivos:
    ```markdown
    <div align="center">
      <strong>🌐 Languages:</strong>
      <a href="README.md">English</a> | 
      <a href="README.pt-BR.md">Português (Brasil)</a>
    </div>
    ```

---

### Tarefa 2: `LocalizationService` em `Veloce.Core`
- **Arquivos:** `src/Veloce.Core/Services/LocalizationService.cs`, `src/Veloce.Core/Models/UserSettings.cs`
- **Responsabilidades:**
  - Adicionar propriedade `Language` ("auto", "pt-BR", "en-US") em `UserSettings.cs`.
  - Criar `LocalizationService` singleton com enum `AppLanguage { PtBr, EnUs }`.
  - Implementar auto-detecção da cultura do sistema (`CultureInfo.CurrentUICulture`):
    - Se idioma iniciar com `pt` -> `PtBr`.
    - Caso contrário -> `EnUs`.
  - Prover propriedades fortemente tipadas para cada string da interface, mensagens de renderização, tooltips e editor de presets.
  - Ao alterar idioma, disparar `PropertyChanged` com `string.Empty` para forçar o re-render instantâneo de todos os bindings WPF conectados.

---

### Tarefa 3: Integração no `MainViewModel` e Persistência
- **Arquivos:** `src/Veloce.App/ViewModels/MainViewModel.cs`
- **Responsabilidades:**
  - Expor `public LocalizationService Loc => LocalizationService.Instance;`.
  - Carregar idioma salvo em `settings.json` na inicialização.
  - Implementar método/comando `ToggleLanguage()`:
    - Alterna entre `PtBr` e `EnUs`.
    - Salva a escolha do usuário em `settings.json`.
    - Atualiza propriedades calculadas (`CutSummaryText`, `CurrentTimeText`, `SelectionDurationText`, `RenderStatus`).

---

### Tarefa 4: Internacionalização da `MainWindow.xaml` e Seletor Visual
- **Arquivos:** `src/Veloce.App/Views/MainWindow.xaml`, `src/Veloce.App/Views/MainWindow.xaml.cs`
- **Responsabilidades:**
  - Adicionar botão seletor de idioma no cabeçalho ou barra de transporte:
    `[ 🌐 EN | PT ]` com feedback visual do idioma ativo.
  - Substituir strings estáticas por `{Binding Loc.PropertyName}` nos botões de transporte, atalhos, painel de presets e painel de render.
  - Atualizar mensagens de status dinâmicas em `MainWindow.xaml.cs`.

---

### Tarefa 5: Internacionalização da `PresetEditorWindow`
- **Arquivos:** `src/Veloce.App/Views/PresetEditorWindow.xaml`, `src/Veloce.App/Views/PresetEditorWindow.xaml.cs`
- **Responsabilidades:**
  - Substituir textos estáticos por `{Binding Loc...}` ou bindings ao `LocalizationService`.
  - Traduzir tooltips e títulos das seções (Interpolação, Ponderação, Salvar, Cancelar, Excluir).

---

### Tarefa 6: Testes Automatizados da Internacionalização
- **Arquivos:** `VeloceTests/LocalizationTests.cs` (no projeto de teste em scratch)
- **Responsabilidades:**
  - Testar chave por chave: garantir que nenhuma propriedade retorne nula ou vazia em ambos os idiomas.
  - Testar alternância de idioma e emissão correta de `PropertyChanged`.
  - Testar detecção de cultura automática.

---

## 🧪 3. Critérios de Sucesso e Verificação
1. Abrir o app com Windows em português: inicializa em português.
2. Clicar no botão `[ 🌐 EN ]`: interface inteira (botões, atalhos, sliders, presets e barra de status) muda instantaneamente para inglês sem fechar a janela.
3. Fechar e reabrir o app: a escolha de idioma permanece salva.
4. Suíte de testes unitários passando 100%.
5. Compilação da solução com `0 erros e 0 avisos`.
