# Contribuir com o TagForge

Abra uma issue descrevendo o comportamento observado, a versão do Windows e os passos para reproduzir. Use exemplos fictícios, como `Artista A - Faixa B (DJ C Remix).mp3`, e informe os valores esperados para artista, título e nome de arquivo.

## Desenvolvimento

- Compile o projeto conforme o [README](README.md). A interface WPF fica nas janelas da raiz, os modelos ficam em `Models` e as regras de pesquisa, prévia e gravação ficam em `Services`.
- Para alterações no identificador, considere músicas homônimas, artistas com palavras repetidas, colaborações, remixes e fontes conflitantes. Mantenha a distinção entre pista pública, gravação e versão.
- Para mudanças de gravação e renomeação, confira em cópias descartáveis quais campos e caminhos mudaram. Inclua os passos de validação no pull request.
- Não inclua credenciais, dados de usuários, executáveis, arquivos de áudio ou pesos de modelos.

## Segurança

Se encontrar uma vulnerabilidade, use o canal privado de segurança do repositório quando disponível. Evite publicar detalhes sensíveis em uma issue. Se uma chave tiver sido exposta, revogue-a no serviço de origem.
