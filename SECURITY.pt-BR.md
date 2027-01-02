# Segurança e privacidade

[English](SECURITY.md)

O Ohm conversa com aparelhos dos quais você depende. Durante o
desenvolvimento, uma leitura HID em loop derrubou um mouse e um fone do USB
por horas. As regras abaixo existem por isso, e o código as impõe.

## Regras que o código impõe

| Regra | Onde |
|---|---|
| Ler só sob demanda (leitura completa): abrir o app, login do Windows, botão Atualizar e o Windows avisar que um aparelho conectou (uma leitura só desse aparelho, no máximo uma a cada 10 s). A leitura completa nunca roda em timer | `Core/ReadingService.cs` |
| A leitura por tempo (a cada 5 minutos; 1, 15, 30 ou desligada nas Configurações) não varre nada: só relê aparelhos que já estão na lista com valor, com a pergunta normal de bateria. Quem não responde é perguntado menos vezes, até 15 minutos de intervalo. Um mouse que não respondeu recebe mais uma pergunta quando o ponteiro se move, com pelo menos 30 s de intervalo, que dobra a cada falha. Pausa em jogos e tela cheia e fica desligada com **Só escutar** | `Core/ReadingService.cs` (`ReadKnown`) |
| Um handle aberto uma vez, leitura contínua, **um único** `CancelIoEx` no fim | `Interop/HidPassiveReader.cs` |
| Nunca abrir as coleções de mouse (`0x01`/`0x02`) ou teclado (`0x01`/`0x06`) de sistema | `HidInventory.IsSystemReserved` |
| Nunca leitura bloqueante em coleção sem relatório de entrada | `HidPassiveReader.Open` |
| Aparelho sumiu no meio da operação: parar de tocar nele | laço do `HidPassiveReader` |
| Escrita só por uma porta, para consultas de bateria e verificações de versão e estrutura necessárias à leitura, uma por vez, esperando a resposta, no máximo 48 por leitura somando todos os aparelhos | `Interop/HidRequest.cs` (o único `WriteFile` do projeto) |
| Cada aparelho precisa de autorização para receber uma pergunta de bateria. A permissão está vinculada à identidade HID no Windows. Permissões antigas por marca são ignoradas | `HidRequest` |
| **Só escutar**, nas Configurações, desliga toda pergunta, até nos aparelhos permitidos | `HidRequest` |
| Modelo relatado com problema entra numa lista de bloqueio e nunca recebe pergunta, mesmo permitido | `HidRequest.Blocked` |
| Nenhum código de internet no app e no OhmScan fora do atualizador, que só aceita este repositório | conferido pelo `tools/diag --selftest` |
| A varredura HID pede strings ao aparelho, então nunca roda em timer | `Interop/HidInventory.cs` |
| Nunca inventar número. Sem dado é "sem dado", nunca "0%" | todos os providers |

Entre uma leitura e outra, fica ao vivo só o que não toca no aparelho: a
escuta passiva que já está aberta e o percentual do Bluetooth que o próprio
Windows guardou. Passar o mouse no widget nunca dispara leitura.

## O que o Ohm manda para o aparelho

- **Só escuta**: Attack Shark, M900 Pro 8K, Rapoo, Incott, DualSense, Switch Pro Controller,
  controles XInput e Bluetooth (no Bluetooth ele lê o valor que o Windows
  guardou; nada vai pelo rádio).
- **Pergunta a bateria**: Logitech, Razer, SteelSeries, HyperX, Corsair, o
  protocolo Compx (ATK, VXE, VGN, Pulsar, Dareu), ASUS ROG, GameSir e parte das
  outras marcas. Só a pergunta de leitura, nunca comando que mude configuração.
- Protocolos que exigem repetir a pergunta até duas respostas baterem ficam de
  fora de propósito.

O mouse ATK 1K DONGLE-PAW usa uma consulta de bateria por feature, com
resposta interrupt, por leitura. O Mercury I / M1 usa três
consultas sequenciais por leitura, com um envio e uma resposta por consulta.
O provider verifica receptor `0005`, fone `0007` e o ponteiro da estrutura
antes de ler quatro bytes da capacidade. Os endereços ficam fixos no provider.
Os formatos ATK foram obtidos de capturas locais e da análise do firmware,
com validação nos aparelhos. Os comandos e endereços estão documentados em
[aparelhos suportados](docs/aparelhos-suportados.md#leitura-dos-aparelhos-atk-conferidos).

Teclados no 8K Wireless Receiver (`372E:106C`) precisam de mais de um pacote
para a pergunta de bateria: cinco para a pergunta e depois uma confirmação para
cada pacote da resposta. São 10 escritas por leitura, mais 5 quando o teclado
avisa algo sozinho no meio, e nunca mais de 16. Cada pacote espera o teclado,
nenhum é enviado duas vezes, e um teclado dormindo recebe só um.

## Privacidade

- Sem telemetria, sem conta, sem servidor. O único acesso à internet é o
  atualizador consultando o GitHub Releases.
- O Ohm grava só em `%LOCALAPPDATA%\Ohm\`: `settings.json` (um que não possa
  ser lido fica guardado como `settings.unreadable-<data>.json`), `state.json`
  (último valor de cada aparelho), `ohm.log` e, enquanto o histórico de bateria estiver
  ligado (o padrão em instalações novas), `battery-history.json` com data,
  porcentagem e estado de carga de cada aparelho.
- O **Mandar meu aparelho** salva um `.txt` em `%LOCALAPPDATA%\Ohm\envios\`
  depois de tirar números de série, endereços Bluetooth, o nome do PC, o nome
  de usuário e os Bluetooth que não são periférico (celular, caixa de som,
  carro). Você vê o arquivo antes de mandar, e quem manda é você. Um relato no
  GitHub é público.

## Se um aparelho se comportar mal

Se um aparelho travou, sumiu do USB ou ficou estranho depois de abrir o Ohm:

1. Feche o Ohm (ícone da bandeja > Sair) e replugue o dongle.
2. Conte para nós: abra um [relato](https://github.com/CasTiaL06/Ohm/issues)
   com o modelo do aparelho, qual software do fabricante estava aberto e o fim
   do `ohm.log` (Configurações > Avançado > Abrir pasta de dados). O log pode
   ter caminhos com o seu nome de usuário do Windows; tire antes.

Se a causa for um provider que pergunta, aquele aparelho é desligado numa
versão nova primeiro e investigado depois.

## Relatar uma vulnerabilidade

Não conte os detalhes em um relato público. Abra a
[página Advisories](https://github.com/CasTiaL06/Ohm/security/advisories) e
escolha **Report a vulnerability**; só quem mantém o projeto vê. Se o botão não
aparecer, abra um relato pedindo só um contato privado, sem detalhes.
