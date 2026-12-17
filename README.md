# TagForge

**[Baixar o TagForge completo · Beta 1 para Windows x64](https://github.com/feradomu/TagForge/releases/download/v2.43.0-beta.1/TagForge-2.43.0-beta.1-Windows-x64.zip)** · [Guia passo a passo](GUIA.md) · [Notas e SHA-256](https://github.com/feradomu/TagForge/releases/tag/v2.43.0-beta.1)

Extraia o ZIP inteiro e abra **TagForge.exe**. O pacote completo inclui .NET, rsgain, yt-dlp, fpcalc e o modelo CLAP. As chaves de serviços externos são pessoais. A Beta 1 é um pré-lançamento. Comece com cópias de algumas músicas.

Organizador de bibliotecas musicais para DJs no Windows, desenvolvido em C# com WPF e .NET 10.

O TagForge lê os nomes dos arquivos e as tags das músicas, procura créditos em catálogos e apresenta sugestões para revisão. Você pode corrigir os dados dentro da música e manter o caminho usado pelas playlists, ou mudar apenas o nome do arquivo.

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

## Compilar a partir do código-fonte

Para desenvolver o TagForge, use o código do repositório. Em um computador Windows com Git e o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10), execute no PowerShell:

```powershell
git clone https://github.com/feradomu/TagForge.git
Set-Location TagForge
dotnet restore TagForge.csproj
dotnet build TagForge.csproj -c Release --no-restore
dotnet run --project TagForge.csproj -c Release --no-build
```

Use o projeto `TagForge.csproj` como ponto de entrada. O nome interno `CueForge` ainda aparece em namespaces e caminhos de compatibilidade.

## Pesquisa musical

A Central compara as fontes habilitadas e pode reformular a pesquisa por até duas rodadas adicionais. Considera nomes, duração, ISRC e a versão indicada no arquivo. Repetir a consulta ao mesmo serviço não gera outro voto. Catálogos podem compartilhar dados de uma mesma distribuidora. Uma concordância é uma sugestão para revisão.

- **MusicBrainz, Apple Music/iTunes, Deezer e Discogs** fornecem candidatos. O Discogs requer token.
- **SoundCloud e YouTube** usam a busca pública não oficial do yt-dlp para consultar metadados. Essa integração depende dos sites e pode deixar de funcionar.
- **Google e Spotify** abrem uma pesquisa no navegador.
- **NVIDIA NIM** pode comparar candidatos já encontrados. A revisão é opcional e usa uma chave própria. Disponibilidade, limites e custos dependem do provedor.

## Ferramentas opcionais

Quem baixou a Beta 1 completa já tem estas ferramentas na pasta Tools. As instruções abaixo são para quem compila o código ou usa a edição básica. Os executáveis e pesos externos ficam fora do Git. Para habilitar cada recurso, instale os arquivos correspondentes no caminho indicado, relativo à raiz do projeto, e compile novamente. Mantenha as bibliotecas auxiliares e licenças da distribuição original.

| Recurso | Origem | Caminho |
| --- | --- | --- |
| Busca pública | [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases) | `Tools/YtDlp/yt-dlp.exe` |
| Impressão acústica para AcoustID | [Chromaprint](https://github.com/acoustid/chromaprint/releases) | `Tools/fpcalc.exe` |
| Análise de volume | [rsgain](https://github.com/complexlogic/rsgain/releases) | `Tools/Rsgain/rsgain.exe` |
| Similaridade sonora | [CLAP HTSAT](https://huggingface.co/Xenova/clap-htsat-unfused) | `Tools/Clap/models/Xenova/clap-htsat-unfused/onnx/audio_model_quantized.onnx` |

## Privacidade

Para trabalhar localmente, use a edição manual e mantenha as consultas externas desativadas. Configure as credenciais pessoais em **Configurações**. O aplicativo usa o Gerenciador de Credenciais do Windows para as chaves.

As buscas podem enviar nomes, títulos, créditos, duração e identificadores aos serviços consultados. O AcoustID recebe uma impressão acústica. Quando configurado e acionado, o AudD envia um trecho de áudio de até 22 segundos. O NIM recebe o nome do arquivo e evidências textuais. Navegar para um provedor também compartilha os termos da busca com ele.

Não anexe sua biblioteca, chaves, caches, logs completos ou playlists reais a issues. Para relatar problemas, use nomes fictícios e descreva o resultado esperado.

## Contribuições e licença

Veja [como contribuir](CONTRIBUTING.md). O código original do TagForge está disponível sob a [licença MIT](LICENSE). As bibliotecas, ferramentas externas e modelos mantêm suas respectivas licenças. Consulte [créditos e avisos de terceiros](THIRD-PARTY-NOTICES.txt).
