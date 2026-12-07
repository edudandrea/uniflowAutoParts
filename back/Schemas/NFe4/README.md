# Schemas NF-e 4.00

Fonte oficial publicada pela SVRS em 07/12/2026, pacote `PL_010i_v1.02.zip` (NT 2025.002 v1.60 e NT 2026.011 v1.00), que também incorpora os grupos do Simples Nacional da NT 2026.005.

SHA-256 do pacote `47816c411efac8b585e98d2f7526e9ccf30c96aa4824599f3684270adaf5f25b`.

- Documentos: https://dfe-portal.svrs.rs.gov.br/Nfe/Documentos
- Pacote: https://dfe-portal.svrs.rs.gov.br/NFE/DownloadArquivoEstatico/?sistema=NFE&tipoArquivo=2&nomeArquivo=PL_010i_v1.02.zip
- Os cinco arquivos XSD foram extraídos sem alterações. A geração usa os grupos de NF-e 55 suportados e valida o XML assinado localmente antes de reservar o número e transmitir.

A validação XSD não substitui as regras de negócio e a autorização do serviço da SEFAZ. A operação só passa para `Autorizada` com retorno, chave, ambiente, digest e protocolo correspondentes ao XML transmitido.