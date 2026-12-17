<p align="center">
  <img src=".github/tagforge.svg" width="100%" alt="TagForge — organizador de músicas para Windows" />
</p>

<p align="center">
  <strong>Corrija nomes e capas, identifique remixes e organize sua biblioteca de DJ.</strong><br/>
  Confira cada mudança antes de gravar.
</p>

<p align="center">
  <a href="https://github.com/feradomu/TagForge/releases/download/v2.43.0-beta.2/TagForge-2.43.0-beta.2-Windows-x64.zip"><img src=".github/download.svg" width="288" alt="Baixar o TagForge para Windows x64" /></a>
  <br/>
  <sub>Beta 2 &nbsp; · &nbsp; ZIP de 131 MiB &nbsp; · &nbsp; Sem instalação &nbsp; · &nbsp; Licença MIT</sub>
</p>

<p align="center">
  <a href="GUIA.md"><strong>Guia passo a passo</strong></a> &nbsp; · &nbsp;
  <a href="https://github.com/feradomu/TagForge/releases/tag/v2.43.0-beta.2">Notas e SHA-256</a> &nbsp; · &nbsp;
  <a href="#privacidade">Privacidade</a> &nbsp; · &nbsp;
  <a href="https://github.com/feradomu/TagForge/issues">Relatar um problema</a>
</p>

> **Primeira vez?** Extraia o ZIP inteiro e abra **TagForge.exe**. Mantenha a pasta `Tools` e as DLLs junto do programa. Por ser uma versão beta, comece com cópias de algumas músicas.

## Veja o que muda no player

Imagine que o arquivo se chame `LIA - HORIZONTE (DJ LUA REMIX) FINAL.mp3`. Depois de conferir quem canta e quem fez o remix, você pode corrigir o que o player mostra sem mudar o caminho da música.

| Campo | Antes | Depois de revisar |
| :--- | :--- | :--- |
| Artista | DJ Lua | **Lia** |
| Título | HORIZONTE FINAL | **Horizonte (DJ Lua Remix)** |

Esses dados internos são as *tags*. Se você também quiser organizar os nomes no Explorador do Windows, use a opção de renomear.

## Primeiros passos

1. Clique em **Abrir pasta** e marque as faixas. Confira se há músicas marcadas fora do filtro atual.
2. Escolha **Analisar** para preparar sugestões. Em **Pesquisar online**, compare os resultados e abra as fontes quando precisar confirmar uma versão.
3. Em **Revisar**, confira artista, título, participações e remixers. A publicação da música original pode ter créditos diferentes dos de um remix.
4. Escolha a ação de acordo com o que deseja mudar.

| Ação | O que muda | O que permanece |
| --- | --- | --- |
| Só gravar tags | Dados internos da música | Nome e caminho |
| Só renomear arquivos | Nome do arquivo usando a prévia | Tags internas |

Renomear pode quebrar referências de playlists. Para o primeiro uso, trabalhe com cópias de algumas músicas e conserve um backup da biblioteca e das playlists.

## O que dá para fazer

| Se você quer… | Use o TagForge para… |
| --- | --- |
| Identificar uma música | Comparar o nome do arquivo, as tags, a duração, o código da gravação (ISRC) e, quando disponível, uma impressão digital do áudio. |
| Conferir um remix | Pesquisar em catálogos, YouTube e SoundCloud, abrir as fontes e comparar versões. Em caso de dúvida, o programa pode refazer a busca e deixar a decisão para você. |
| Arrumar várias faixas de uma vez | Corrigir artista, título, álbum, gênero e outros dados, remover textos de divulgação ou trocar capas. Conferir a prévia antes de gravar. |
| Achar músicas para um set | Buscar e salvar filtros por ritmo (BPM), tom, energia, gênero ou dados ausentes. Comparar músicas pelo som e revisar pontos de entrada e saída. |
| Separar cópias de versões diferentes | Conferir grupos de duplicatas, escolher o arquivo que deseja manter e mandar os demais para uma quarentena recuperável. |
| Reduzir diferenças de volume | Medir o volume e gravar ajustes de ReplayGain para players compatíveis. Também é possível verificar problemas de áudio e converter cópias para WAV. |
| Preservar playlists | Consultar referências de um XML do Rekordbox antes de renomear e exportar uma cópia com caminhos corrigidos quando disponível. |
| Voltar atrás | Desfazer o último lote de tags ou nomes, reverter o ReplayGain ou restaurar a última quarentena pelos comandos específicos. |

## Pesquisa musical

A Central compara as fontes habilitadas e pode reformular a pesquisa por até duas rodadas adicionais. Considera nomes, duração, ISRC e a versão indicada no arquivo. Repetir a consulta ao mesmo serviço não gera outro voto. Catálogos podem compartilhar dados de uma mesma distribuidora. Uma concordância é uma sugestão para revisão.

- **MusicBrainz, Apple Music/iTunes, Deezer e Discogs** fornecem candidatos. O Discogs requer token.
- **SoundCloud e YouTube** usam a busca pública não oficial do yt-dlp para consultar metadados. Essa integração depende dos sites e pode deixar de funcionar.
- **Google e Spotify** abrem uma pesquisa no navegador.
- **NVIDIA NIM** pode comparar candidatos já encontrados. A revisão é opcional e usa uma chave própria. Disponibilidade, limites e custos dependem do provedor.

## Privacidade

Para trabalhar localmente, use a edição manual e mantenha as consultas externas desativadas. Configure as credenciais pessoais em **Configurações**. O aplicativo usa o Gerenciador de Credenciais do Windows para as chaves.

As buscas podem enviar nomes, títulos, créditos, duração e identificadores aos serviços consultados. O AcoustID recebe uma impressão acústica. Quando configurado e acionado, o AudD envia um trecho de áudio de até 22 segundos. O NIM recebe o nome do arquivo e evidências textuais. Navegar para um provedor também compartilha os termos da busca com ele.

Não anexe sua biblioteca, chaves, caches, logs completos ou playlists reais a issues. Para relatar problemas, use nomes fictícios e descreva o resultado esperado.

## Para desenvolvedores

<details>
<summary><strong>Compilar no Windows e configurar as ferramentas externas</strong></summary>

### Compilar a partir do código-fonte

O programa usa C#, WPF e .NET 10. Quem baixou a edição completa pode pular esta seção.

Para desenvolver o TagForge, use o código do repositório. Em um computador Windows com Git e o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10), execute no PowerShell:

```powershell
git clone https://github.com/feradomu/TagForge.git
Set-Location TagForge
dotnet restore TagForge.csproj
dotnet build TagForge.csproj -c Release --no-restore
dotnet run --project TagForge.csproj -c Release --no-build
```

Use o projeto `TagForge.csproj` como ponto de entrada. O nome interno `CueForge` ainda aparece em namespaces e caminhos de compatibilidade.

### Ferramentas opcionais

Quem baixou a Beta 2 completa já tem estas ferramentas na pasta Tools. As instruções abaixo são para quem compila o código ou usa a edição básica. Os executáveis e pesos externos ficam fora do Git. Para habilitar cada recurso, instale os arquivos correspondentes no caminho indicado, relativo à raiz do projeto, e compile novamente. Mantenha as bibliotecas auxiliares e licenças da distribuição original.

| Recurso | Origem | Caminho |
| --- | --- | --- |
| Busca pública | [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases) | `Tools/YtDlp/yt-dlp.exe` |
| Impressão acústica para AcoustID | [Chromaprint](https://github.com/acoustid/chromaprint/releases) | `Tools/fpcalc.exe` |
| Análise de volume | [rsgain](https://github.com/complexlogic/rsgain/releases) | `Tools/Rsgain/rsgain.exe` |
| Similaridade sonora | [CLAP HTSAT](https://huggingface.co/Xenova/clap-htsat-unfused) | `Tools/Clap/models/Xenova/clap-htsat-unfused/onnx/audio_model_quantized.onnx` |

</details>

## Contribuições e licença

<img src="Assets/TagForge.png" width="54" align="left" alt="Ícone do TagForge" />

**TagForge por [DJ Fer](https://github.com/feradomu)**<br/>
Baixe o [kit visual](https://github.com/feradomu/TagForge/releases/download/v2.43.0-beta.2/TagForge-Marca.zip) ou individualmente em [logotipo SVG](Assets/TagForgeLogo.svg), [logotipo PNG](Assets/TagForgeLogo.png), [símbolo SVG](Assets/TagForgeIcon.svg), [ícone PNG](Assets/TagForge.png) e [ícone para Windows](Assets/TagForge.ico).

Veja [como contribuir](CONTRIBUTING.md). O código original do TagForge está disponível sob a [licença MIT](LICENSE). As bibliotecas, ferramentas externas e modelos mantêm suas respectivas licenças. Consulte [créditos e avisos de terceiros](THIRD-PARTY-NOTICES.txt).
