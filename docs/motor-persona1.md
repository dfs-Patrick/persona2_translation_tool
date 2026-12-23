# Motor do Persona 1 (PSP, US)

[← Motores](motores.md)

Motor `persona1-psp` para `ULUS-10432` (*Shin Megami Tensei: Persona*, versão americana). O
texto do jogo é inglês e a tradução vai para o PT-BR. Código em
`src/GameTranslationEngine.Core/Persona1/` e `Engines/Persona1Engine.cs`.

## O que o motor lê

| Fonte | Arquivo na ISO | TBF | O que é |
|---|---|---|---|
| Eventos | `pack/E0.BIN` … `E4.BIN` | `e0_0000.tbf` (um por trecho) | Diálogos dos eventos, com o falante (`{ff1b}Nome`) |
| Negociação | `pack/talk/*.BIN` | `talk_slime.tbf` … | Falas dos demônios ao negociar |

As falas de sistema (tela de dificuldade, apresentação de personagens em rosa, menus, itens,
magias) **ainda não são lidas**: ficam em outros formatos e imagens.

## Formato do texto

- Palavras de 16 bits **big-endian**. `0x0000` é o espaço, `0x101–0x11a` são a–z, `0xe0–0xf9`
  A–Z, `0xd0–0xd9` os dígitos; `. , ? ! ' - :` têm token próprio.
- `0xff03` quebra a linha; `0xff02` termina a mensagem (nos eventos), `0xfff5` (negociação).
- Todo outro token vira `{hhhh}` no TBF (`{ff1b}` marca o falante, `{ff07}` é o nome do herói,
  `{ff18}` liga/desliga cor…). A tradução precisa manter esses códigos, na mesma ordem.
- A fonte não tem acentos: o compilador tira os acentos e avisa (a tradução pode ser escrita
  com acento; o aviso só informa quantas letras foram simplificadas).

## Eventos (E0–E4)

O arquivo é uma lista de pares (início, fim) de `u32` em um cabeçalho de 0x800 bytes, com os
trechos alinhados a 0x800. Cada trecho é um script (bytecode de palavras big-endian) com os
diálogos no meio do fluxo. O que aponta para uma posição do script está gravado como `u32`
little-endian (descritores, pontos de entrada, a tabela do fim). Quando uma fala cresce, o resto
do trecho anda junto e **todo `u32` que apontava para uma posição depois dela é corrigido**; o
trecho cresce e os seguintes no arquivo andam (o cabeçalho é refeito). Um disco de teste com
uma fala maior funcionou no PPSSPP (a cena de abertura no colégio).

## Negociação (talk)

Cabeçalho com os offsets das seções; a primeira é uma tabela de 2048 `u32` com o offset de cada
mensagem (`0xffffffff` = nenhuma). Mensagens alteradas vão para o fim do arquivo e a tabela
aponta para elas (o arquivo cresce). **Ainda não testado no jogo.**

## Compilação

`P1Compiler` junta as traduções, refaz os arquivos que mudaram e usa `IsoRebuild`: arquivo que
cresce vai para o fim da ISO (a ISO fica maior). Depois a ISO é lida de volta e conferida.
O EBOOT é criptografado e não é tocado.

## Pendências

- Acentos (exigiria editar a fonte, em imagem).
- Falas de sistema, menus, itens, magias, demônios e imagens com texto.
- Teste das negociações e de mais trechos de evento no emulador.
- O texto traduzido é pequeno diante do total (27 mil mensagens): o projeto em
  `lab/persona-1` traz o começo do jogo e os textos repetidos.
