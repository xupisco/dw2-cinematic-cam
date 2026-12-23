# Cinematic Cam: plano

Câmera que filma a partida: segue naves, faz órbita e troca de cena sozinha. Ideia do Leandro (2026-12-22).

## Feito (2026-12-22)

- [x] Órbita do objeto selecionado (`Ctrl+Alt+C`), com o seguir do próprio jogo. Visto no jogo: planeta e nave, inclusive em warp.
- [x] Setas ← → pelos locais de interesse (`Places.cs`); só o que é do jogador ou o que uma mensagem já contou.
- [x] Três tipos de cena (`Shots.cs`): órbita, parada e passagem; ↑ troca o ângulo.
- [x] Movimento sorteado a cada cena (`Style.cs`); o lado do giro alterna.
- [x] Troca automática com ↓ (`Director.cs`). O Espaço é a pausa padrão do jogo, por isso a seta.
- [x] Filma sem selecionar: `LockedOnItem` responde o objeto em cena e `SetView` recebe ele. Clicar em algo solta a trava só por
  `SetSelectedObject`, e o mod a prende de novo; ir a um lugar (`ZoomToItem`, `MoveViewNoZoom`) encerra a câmera.
- [x] Opções no launcher; automático ligado por padrão (pedido do Leandro).
- [x] Sorteio dos tipos de cena com mais peso para a órbita; a câmera não começa dentro de base ou planeta.
- [x] Textos, capa (`tools\build-thumbnail.ps1`) e repositório.

## Falta

- [x] Roda do mouse desliza até a distância nova (antes, 12% de um quadro para o outro; o log mostrava ~208 px).
- [x] Fotografia (`Picture.cs`, 2026-12-22): parada e órbita testam 60 a 90 ângulos, dão nota a cada quadro e sorteiam entre os 5
  melhores. Conta planeta ou lua atrás (inteiro, ou como fundo quando não cabe; cortado perde ponto), luz da estrela de lado (1 em
  4 paradas contra a luz), naves no quadro, objeto no terço. Lente do jogo: 45° na vertical, então acima de uns 20° de altura o que
  está longe sai por cima. Luz: `EffectHelper.CalculateSunData`, da estrela para o objeto. O log diz o que cada quadro tem.
- [x] A estrela aparece na visão de perto (captura dele, 2026-12-22 21:39), com direção e tamanho aparente reais
  (`EffectHelper.DetermineViewPositionAndScale`). Contraluz (1 em 4; 2 em 5 com colônia, pelas luzes das cidades) procura a estrela
  no quadro; filmando um planeta, metade das contraluzes mira a estrela na borda dele.
- [x] Esc encerra a câmera sem abrir o menu (`InputSystem.HandleSpecialKeys`).
- [x] Naves sozinhas no espaço: no máximo 2 na lista, no fim e sem urgência (menos em batalha).
- [x] Quadros com a estrela vistos no jogo (2026-12-22 21:49); proteção do shader dos motores e Esc também.
- [x] Tempo por lugar (`Director.Worth`, contando `Picture.Around.Things`: naves em volta, 3 por planeta ou lua, 2 com cidades):
  menos de 2, 15 s; até 6, 25 s; até 14, 2 ângulos; até 29, 3; daí em diante, 4 (~95 s). Cortes no mesmo lugar evitam ângulos a
  menos de uns 30° do anterior.
- [x] Ritmo novo rodou 20 minutos no jogo, 227 cenas, sem erro (2026-12-22 22:19).
- [ ] Fotografia na passagem: escolher o lado da nave pelo fundo e pela luz.
- [ ] Ver no jogo: passagem (distância depende da velocidade real das naves), batalha, troca automática por um tempo longo.
- [x] **0.1.0 publicada** (2026-12-22, assinada, só na Steam, Workshop 3861406637, junto com o UI Themes 0.14.0 e o pt-BR 0.7.0);
  `workshopId` trazido do `mod.json` instalado, os outros manifestos iguais.

## O que se sabe

- Com `Galaxy.LockViewSelectedObject` no objeto selecionado, `ScaledRenderer.Update` chama
  `CameraInfo.SetView(item, originX, originZ, divisor)` a cada quadro. O mod roda logo depois e põe a câmera no lugar.
- Coordenadas da cena: `((originX - GalaxyX) / divisor, y, (originZ - GalaxyY) / divisor)`. Em warp, a origem é a própria nave.
- `Ship.Move` anda na direção de `ReferenceFrame.Forward`, já em coordenadas da cena.
- Entre lugares, corte seco: o voo do jogo não anda dentro de um sistema.
- O jogo às vezes cai ao trocar de cena (`RenderDataHolder.SwapRemoveItem`), visto antes deste mod existir. Um mod que
  corta muito pode mostrar isso mais vezes; olhar o log e o relatório se acontecer.
- Crash de 2026-12-22 21:28 (`InvalidCastException: Texture -> SamplerState` em `DrawEngineExhaust`), no primeiro corte da galáxia
  direto para um planeta com 47 naves: o Refreshed Visual Effects 1.0.46 troca o shader dos motores de dentro do
  `ObtainEffectEngineExhaust`, depois de o jogo já ter fixado o pipeline. Com motor na tela nesse quadro, o jogo cai. `ExhaustGuard`
  segura o shader do começo até o fim do desenho. Tirar quando o autor corrigir (ainda não avisado).
