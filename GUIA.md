# TagForge • Guia da Beta 1 para Windows

[Baixar a versão completa](https://github.com/feradomu/TagForge/releases/download/v2.43.0-beta.1/TagForge-2.43.0-beta.1-Windows-x64.zip) · [Arquivos da Release](https://github.com/feradomu/TagForge/releases/tag/v2.43.0-beta.1)

**Quer só corrigir o artista de uma música?** Abra a pasta, marque a faixa, dê dois cliques nela, edite **Artista**, conclua a edição e escolha **Só gravar tags**. O arquivo conserva o nome e o caminho.

## 1. Baixar e abrir

1. Use o link da versão completa acima. Na página da Release, o arquivo certo é **TagForge-2.43.0-beta.1-Windows-x64.zip**. Os arquivos chamados *Source code* são para desenvolvimento.
2. No Explorador de Arquivos, abra Downloads. Clique com o botão direito no ZIP e escolha **Extrair tudo**. Escolha uma pasta em que você possa gravar.
3. Abra a pasta extraída. Localize **TagForge.exe**. Se o Windows esconder a extensão, procure **TagForge** com o tipo **Aplicativo**.
4. Abra o aplicativo. A janela deve indicar **Beta 1**. O pacote já traz o .NET para Windows x64. Mantenha juntos o executável, as DLLs e a pasta **Tools**. Para acessar pela área de trabalho, crie um atalho.
5. Para o primeiro uso, copie algumas músicas para uma pasta separada. Inclua uma faixa comum e um remix que você conhece bem.

O executável não tem assinatura digital. Para conferir o download, abra o PowerShell na pasta do ZIP e execute:

```powershell
Get-FileHash .\TagForge-2.43.0-beta.1-Windows-x64.zip -Algorithm SHA256
```

Compare a sequência de letras e números com **SHA256SUMS.txt** na mesma Release. Se forem diferentes, descarte o ZIP e baixe novamente.

## 2. Escolher as músicas

1. Na aba **Biblioteca & tags**, marque **Subpastas** antes de abrir a pasta se também quiser incluir os álbuns dentro dela.
2. Clique em **Abrir pasta** e aguarde a leitura. Confira o caminho no topo da biblioteca.
3. A linha selecionada abre os detalhes de uma música. As caixas marcadas definem quais músicas entram no lote. Use **Limpar seleção** antes de marcar uma faixa para trabalhar nela individualmente.
4. Use **Ctrl+F** para procurar um nome. Experimente `artist:"Daft Punk"`, `genre:house` ou `bpm:>=120`. Para encontrar problemas, use **Sem capa**, **Sem gênero** ou **Precisa de atenção**.
5. Um filtro pode esconder músicas que continuam marcadas. Use **Marcar só visíveis** para limitar o lote ao resultado que você está vendo. Confira a quantidade na confirmação.

Para guardar uma busca, abra **Filtros salvos** e escolha **Salvar filtro atual**. Depois use **Carregar filtro**. Para voltar à lista, clique em **Limpar filtros**.

## 3. Analisar e revisar

1. Clique em **Analisar**. Confira o artista, o título e a versão propostos. A análise pode fazer consultas conforme as configurações. Se quiser editar sem pesquisar, vá direto a **Editar tags**.
2. Clique em **Revisar** para conferir dúvidas. Compare o arquivo, o valor atual, a proposta e a fonte. Se houver alternativas, confira **Comparar outras alternativas**.
3. Se apenas um campo estiver correto, marque só esse campo e escolha **Aplicar campos marcados**. Use **Aplicar aqui** para o caso atual. Reserve **Aplicar e lembrar** para associações que você queira reutilizar.
4. Se a fonte trouxer outra gravação, escolha **Rejeitar associação** ou **Ignorar**. Use **Voltar** para retornar à biblioteca.
5. Para correção manual, dê dois cliques na linha ou use **Editar tags**. Confira os créditos e clique em **Concluir edição**. Para escrever os dados no arquivo, siga a seção 5.

**Exemplo fictício** — O arquivo se chama `Lia - Horizonte (DJ Lua Remix).mp3`. Se um catálogo mostrar somente `Horizonte`, você encontrou uma pista sobre a música original. Confira o remix antes de substituir o título. Preserve `Horizonte (DJ Lua Remix)` se essa for a versão correta. Um nome como `Duran Duran` deve permanecer inteiro.

## 4. Pesquisar na internet

1. Marque as músicas e clique em **Pesquisar online**. Na Central, selecione **Iniciar / retomar**.
2. Acompanhe o estado de cada serviço. **Pausar** interrompe a fila entre consultas. **Cancelar** interrompe a operação. Para refazer buscas em vez de usar os resultados salvos, marque **Consultar novamente (ignorar cache)**.
3. Examine o resumo **Motor local** ou **Revisar** e as linhas dos provedores. A Central pode reformular as buscas em até duas rodadas extras. Uma mesma fonte consultada várias vezes continua contando como uma fonte.
4. Selecione o resultado de um provedor e use **Abrir fonte**. Os atalhos **SoundCloud**, **Spotify** e **Google** abrem pesquisas no navegador. As consultas automáticas ao SoundCloud e YouTube usam o yt-dlp para buscar metadados. Uma postagem pode ser de alguém diferente do artista.
5. Para completar apenas lacunas, mantenha **Marcar somente campos vazios**. Para corrigir um valor preenchido, desmarque essa opção e confira todos os campos selecionados. Campos protegidos podem exigir revisão manual.
6. Clique em **Aplicar campos marcados à prévia**. Para uma capa, escolha um resultado com arte disponível e use **Buscar e conferir capa**. Confira se é a edição certa antes de aceitar.
7. Feche a Central, confira a prévia na biblioteca e escolha uma das ações abaixo.

## 5. Escolher o que será alterado

| Quero… | Botão | Resultado |
| --- | --- | --- |
| Corrigir informações que aparecem no player | **Só gravar tags** | Escreve os dados internos das faixas marcadas e mantém os caminhos. |
| Organizar os nomes no Explorador | **Só renomear arquivos** | Usa os dados da prévia para montar nomes e preserva as tags internas. |
| Fazer as duas coisas | Primeiro **Só gravar tags**, depois **Só renomear arquivos** | Permite conferir cada operação separadamente. |

Antes de confirmar uma renomeação, leia os exemplos de antes e depois, a quantidade de bloqueios e o aviso sobre faixas fora do filtro. Uma música já no padrão pode ficar sem alteração. Se houver colisão, confira os arquivos existentes antes de tentar novamente.

**Para quem usa playlists** — Renomear muda o caminho e pode deixar uma faixa ausente no software de DJ. Guarde um backup. Se tiver um XML exportado pelo Rekordbox, use **Mais ferramentas → Ler XML do Rekordbox** antes da operação. Se o TagForge gerar um XML corrigido, confira a cópia antes de importá-la. Mudar só as tags é a opção mais simples quando os caminhos precisam permanecer iguais.

## 6. Limpar dados e trocar capas em lote

1. Limite a seleção às músicas que devem receber a mesma alteração. Expanda **Mais ferramentas**.
2. Escolha **Substituir**, **Apagar campo**, **Limpar URLs, sites, e-mails e contatos** ou **Escolher uma capa para as faixas marcadas**.
3. Revise os valores atuais e propostos. Na limpeza, confira se o texto legítimo foi preservado. Uma capa escolhida em lote vale para todas as faixas marcadas.
4. Use **Preparar alterações** quando a prévia aparecer. Para finalizar, clique em **Só gravar tags**.

## 7. Analisar volume e qualidade

1. Abra **Áudio** e use **Adicionar pasta** se necessário. Confira as faixas visíveis e marcadas.
2. **Verificar qualidade** procura problemas como picos cortados e trechos silenciosos. **Analisar volume** mede o nível usando o rsgain incluído.
3. Confira o ganho sugerido. **Aplicar ReplayGain** grava informações de ganho para players compatíveis. É uma operação própria de gravação. O efeito na reprodução depende de o player ler e habilitar ReplayGain.
4. Para reverter essa operação, use **Desfazer ReplayGain**. Para alterações de áudio, prefira **Corrigir em cópia** ou **Converter WAV** na biblioteca e confira a pasta de destino.

Em **Mais ferramentas → Organizar pelo som**, o modelo CLAP compara características sonoras. Duas músicas parecidas podem ser gravações diferentes. Confira as versões antes de decidir sobre cópias.

## 8. Conferir duplicatas

1. Abra **Duplicatas seguras**. Se necessário, configure **Pasta protegida** e **Ler XML Rekordbox**.
2. Clique em **Selecionar pasta e analisar**. Para repetir a busca na pasta carregada, use **Analisar novamente**.
3. Compare duração, versão, formato e referências em playlists. Confira qual cópia tem os cues e a preparação que deseja conservar. Use **Manter** para a cópia escolhida.
4. Marque **Quarentena** somente nas cópias que pretende retirar. Confira os grupos visíveis e use **Quarentena das marcadas à vista**.
5. Se precisar voltar atrás, use **Restaurar última quarentena**.

## 9. Desfazer e resolver problemas

Na biblioteca, abra **Mais ferramentas → Desfazer**. Confira a descrição e a data do último lote de tags ou nomes antes de confirmar. Arquivos modificados depois da operação podem aparecer como conflito. Verifique os originais antes de fazer outra alteração.

| Problema | O que fazer |
| --- | --- |
| O programa não abre ou falta uma DLL | Extraia o ZIP inteiro em uma pasta nova e abra o executável dali. Confira se o Windows é x64. |
| A pesquisa não retorna nada | Confira a conexão e o estado de cada provedor. Tente novamente sem cache. Use os atalhos do navegador se o site mudou. |
| O título está certo, mas o artista está errado | Aplique apenas o título e confira os créditos da versão específica antes de editar o artista. |
| Um campo não pode ser marcado | Verifique se a versão DJ está protegida ou se o campo já está preenchido. |
| O volume ou a busca pública está indisponível | Confira se baixou a Beta 1 completa e se a pasta Tools está ao lado do executável. |
| O arquivo não pode ser gravado | Feche outros aplicativos que estejam usando a faixa e confira as permissões da pasta e o atributo somente leitura. |
| A versão nova chegou | Extraia em outra pasta. Confira o funcionamento antes de remover a pasta anterior. Configurações e caches locais podem persistir fora da pasta do programa. |

## 10. O que vem incluído e o que usa internet

| Componente | Para que serve | O que mais é necessário |
| --- | --- | --- |
| .NET Desktop 10.0.16 | Executar o TagForge | Windows x64 |
| rsgain 3.8 | Volume e ReplayGain | Arquivos locais compatíveis |
| CLAP quantizado | Comparar o som das faixas | Processamento local |
| fpcalc 1.6.2 | Calcular impressão acústica | Internet e chave própria para consultar o AcoustID |
| yt-dlp 2026.12.12 | Buscar no YouTube e SoundCloud | Internet e disponibilidade dos sites |
| Catálogos e IA | Identificar gravações e revisar opções | Internet. Discogs, AudD e NVIDIA NIM exigem credenciais pessoais quando usados. |

Em **Configurações**, escolha os serviços desejados e use **Salvar ajustes das APIs**. Para o NIM, use **Obter chave** e **Testar e salvar NIM**. Ative **Usar NIM no lote** somente se quiser a revisão online das pendências. Cotas e custos dependem das contas de cada usuário.

Consultas podem compartilhar metadados e identificadores. O NIM recebe o nome do arquivo e informações textuais. O AudD, quando configurado e acionado, envia até 22 segundos de áudio. Confira as [informações de privacidade](https://github.com/feradomu/TagForge#privacidade).

Para [relatar um problema](https://github.com/feradomu/TagForge/issues), informe a versão, o comando usado e o resultado esperado com nomes fictícios. Oculte pastas, chaves, dados pessoais e playlists em imagens e registros.
