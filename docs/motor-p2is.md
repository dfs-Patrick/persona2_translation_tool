# Motor Persona 2: Innocent Sin (`p2is-psp-us`)

[← Sumário](../README.md)

## ISO suportada

*Shin Megami Tensei: Persona 2 — Innocent Sin*, PSP, versão americana **`ULUS-10584`**.
As versões europeia (`ULES-01557`) e japonesa (`ULJM-05884`) são reconhecidas, mas recusadas.

## O que é traduzível

| Grupo no editor | Origem no jogo | Arquivos |
|---|---|---|
| Eventos | `event.bin` (eventos `e*`, cenas de mapa `m*`) | 398 |
| Dungeons | `DNGSCN.BNP` | 160 |
| Mapas | `MMAP01.BNP` … `MMAP06.BNP` | 6 |
| Personas (demo) | `P_DEMO.BNP` (falas das personas ao despertar) | 1 |
| F_BE | `F_BE.BNP` (textos de teste em japonês) | 51 |
| Loja de CDs | `CD_SHOP.BIN` | 1 |
| Contatos com demônios | `TM_EVE.BNP` (18 bancos de falas) | 18 |
| Executável | `EBOOT.BIN` (menus, itens, nomes, salas): 6.716 textos em `EBOOT_01…` e `EBOOT_EXTRA_01…` | 35 |

Ainda **não** traduzíveis:

- imagens com texto (títulos, menus desenhados);
- a lógica dos contatos e o `EVTUNIT2.BNP`, que são preservados como estão;
- 77 registros do inventário do executável sem o marcador de fim esperado: precisam de estudo antes de entrar no catálogo.

### Textos do executável (EBOOT)

Cada texto ocupa um espaço fixo do `EBOOT.BIN`; a tradução **não pode ser maior** que o original
(a compilação aponta a chave e os bytes). Os códigos desconhecidos aparecem como `\xHHHH` e devem ser
mantidos, na mesma ordem. Para os acentos do português o projeto precisa usar o perfil de fonte `pt-br`.
A geração (**Gerar da ISO**) cria só os TBF que faltam, por chave, e nunca sobrescreve o que já foi
traduzido; os textos novos aparecem em `EBOOT_EXTRA_*`. A compilação confere a revisão do EBOOT
(ULUS-10584), os bytes originais, os códigos e o espaço de cada entrada.

### Contatos com demônios

Os bancos de `TM_EVE.BNP` mantêm os códigos de controle como `\xHHHH`; só texto e quebras de linha
mudam. O banco regravado precisa caber nos setores originais: se passar, a compilação diz quantos
bytes faltam e é preciso encurtar as traduções desse arquivo.

## Limites de texto (avisos no editor)

O editor mostra avisos em laranja quando a tradução passa de um limite do jogo. Eles **não impedem salvar**.

| Onde | Limite | Origem do valor |
|---|---|---|
| Diálogos (eventos, dungeons, mapas…) | **~48 caracteres por linha** | maior linha dos 616 scripts originais (percentil 99,9 = 48; só 0,1% passa) |
| Diálogos | **5 linhas por caixa**, contando o nome de quem fala | máximo de linhas entre dois `[wait]` nos originais (4 de texto + o nome) |
| Textos do EBOOT | **somente N bytes permitidos** (o tamanho do texto original) | o texto fica num espaço fixo do executável; passar disso impede a compilação |
| Contatos com demônios | o arquivo todo **não pode crescer** | o banco mantém o tamanho original; o cabeçalho do arquivo mostra "usa X de Y bytes" |

Como a contagem funciona:
- Cada caractere, `\xHHHH`, quebra de linha e espaço vale 2 bytes (uma unidade de 16 bits). Comandos como `[color(...)]`, `[wait]` e `[delay(...)]` não ocupam espaço na linha; os nomes `[tatsuya]`, `[suou]` e `[tatsu]` contam 6 caracteres.
- A linha e a caixa recomeçam em `[wait]`/`[clear]`. As listas de `[choice(n)]…[end_choice]` não entram na conta.
- Nos contatos, o espaço é um só para o arquivo: encurtar uma fala libera bytes para outra mais longa. Se a soma passar, a compilação recusa o arquivo inteiro e o jogo fica com o inglês.
- O limite de caracteres é uma referência medida nos originais; o jogo usa fonte proporcional, então linhas com letras largas podem estourar um pouco antes e com letras estreitas um pouco depois. Teste no PPSSPP.

## Comandos

Comandos aparecem entre colchetes no texto. Mantenha os do original; mude de lugar só
quando a frase traduzida pedir (ex.: uma pausa `[delay(30)]` no ponto certo da frase).

| Comando | Uso |
|---|---|
| `[color(cor)]` | Muda a cor do texto a seguir. Os nomes de quem fala usam `[color(name_green)]`; `[color(white)]` volta ao normal. |
| `[delay(n)]` | Pausa na escrita do texto (n = duração). |
| `[wait]` | Espera o jogador apertar o botão. |
| `[clear]` | Limpa a caixa de diálogo (começa uma nova "página"). |
| `[end]` | Fim da mensagem. Normalmente está nos códigos finais, que a ferramenta mantém sozinha. |
| `[sync]` | Sincroniza o texto com a cena. |
| `[tatsuya]`, `[suou]`, `[tatsu]` | Formas do nome do protagonista, escolhido pelo jogador. Mantenha: o jogo põe o nome escolhido. |
| `[choice(n)]` … `[end_choice]` | Menu de escolha com n opções, uma por linha. |
| `[if(BIT)]`, `[if_not(BIT)]` | A linha seguinte só aparece se a condição do jogo (BIT) for verdadeira/falsa. |
| `[var(msg_var_N)]` | Insere um valor do jogo (ex.: um número). |
| `[item_with_type(item_N)]` | Insere o nome de um item. |
| `[sym(nome)]` | Símbolo especial: `heart` (♥), `lquote`/`rqoute` (aspas do jogo) e outros `unkN`. |
| `[theater_rank]` | Insere o ranking do teatro. |
| `[space]`, `[half_tab]`, `[dbl_tab]` | Espaçamentos. |

Cores aceitas em `[color(…)]`: `name_green`, `white`, `white1`, `white_1`, `white_5`,
`default`, `light_blue`, `lime`, `lime2`, `orange`, `yellow`, `teal`, `fuschia`,
`light_gray`, `green`, `black`, `blue`, `pink`, `rank`.

Os nomes seguem os da v2, para que TBF antigos continuem válidos.

## Caracteres

Os do jogo em inglês mais os do perfil de fonte **pt-br** (acentos, `"`, `_`, `°`, `º`, `ª`).
Veja [Fontes e caracteres](fontes.md).

## Como funciona por dentro

O [Mapa do processo](../MAPA.md) descreve cada etapa (ler a ISO, abrir os pacotes, decifrar o
executável, decodificar os scripts, remontar e conferir), com o motivo de cada uma e o que
se aprendeu com a v1 e a v2.
