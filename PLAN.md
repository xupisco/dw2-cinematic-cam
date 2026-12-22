# Cinematic Cam: plano

Câmera que filma a partida: segue naves, faz órbita e troca de cena sozinha. Ideia do Leandro (2026-12-22).

## Feito (2026-12-22)

- [x] Órbita do objeto selecionado (`Ctrl+Alt+C`), com o seguir do próprio jogo. Visto no jogo: planeta e nave, inclusive em warp.
- [x] Setas ← → pelos locais de interesse (`Places.cs`); só o que é do jogador ou o que uma mensagem já contou.
- [x] Três tipos de cena (`Shots.cs`): órbita, parada e passagem; ↑ troca o ângulo.
- [x] Movimento sorteado a cada cena (`Style.cs`); o lado do giro alterna.
- [x] Troca automática com ↓ (`Director.cs`). O Espaço é a pausa padrão do jogo, por isso a seta.
- [x] Textos, capa (`tools\build-thumbnail.ps1`) e repositório.

## Falta

- [ ] Ver no jogo: passagem (distância depende da velocidade real das naves), batalha, troca automática por um tempo longo.
- [ ] Capturas para a galeria, com a interface escondida.
- [ ] Versão 0.1.0 e publicação pelo launcher; trazer `workshopId` e manifestos de volta.
- [ ] Talvez: velocidade do giro e duração das cenas como opções no launcher.

## O que se sabe

- Com `Galaxy.LockViewSelectedObject` no objeto selecionado, `ScaledRenderer.Update` chama
  `CameraInfo.SetView(item, originX, originZ, divisor)` a cada quadro. O mod roda logo depois e põe a câmera no lugar.
- Coordenadas da cena: `((originX - GalaxyX) / divisor, y, (originZ - GalaxyY) / divisor)`. Em warp, a origem é a própria nave.
- `Ship.Move` anda na direção de `ReferenceFrame.Forward`, já em coordenadas da cena.
- Entre lugares, corte seco: o voo do jogo não anda dentro de um sistema.
- O jogo às vezes cai ao trocar de cena (`RenderDataHolder.SwapRemoveItem`), visto antes deste mod existir. Um mod que
  corta muito pode mostrar isso mais vezes; olhar o log e o relatório se acontecer.
