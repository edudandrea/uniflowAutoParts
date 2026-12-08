export interface ParcelaFiscal {
  nota: string;
  serie: string;
  natureza: string;
  indice: number;
  parcela: string | null;
  vencimento: string;
  valor: number;
}

export interface TituloCompra extends ParcelaFiscal {
  entradaId: number;
  fornecedorId: number | null;
  fornecedor: string | null;
}

export interface TituloVenda extends ParcelaFiscal {
  notaId: number;
  clienteId: number | null;
  cliente: string;
}

export interface ContasPagarResumo {
  hoje: string;
  titulos: TituloCompra[];
  fornecedores: { id: number; nome: string }[];
  naturezas: string[];
}

export interface ContasReceberResumo {
  hoje: string;
  titulos: TituloVenda[];
  clientes: { id: number; nome: string }[];
  naturezas: string[];
}

export interface FinanceiroMes {
  mes: string;
  saidas: number;
  totalSaidas: number;
  compras: number;
  totalCompras: number;
}

export interface FinanceiroResumo {
  serie: FinanceiroMes[];
  documentos: DocumentoFinanceiro[];
}

export interface DocumentoFinanceiro {
  id: number;
  origem: 'saida' | 'compra';
  tipo: string;
  numero: string;
  serie: string;
  emissao: string;
  nome: string | null;
  valor: number;
}

export type DocumentoReferenciaCaixa = DocumentoFinanceiro & { dia: string };

export interface ReferenciaCaixa {
  documentos: DocumentoReferenciaCaixa[];
}

export interface DashboardResumo {
  faturamento: number;
  total: number;
  margem: number | null;
  comparacao: { valor: number; quantidade: number } | null;
  serie: { dia: string; valor: number; quantidade: number }[];
  produtos: { id: number; descricao: string; sku: number; quantidade: number }[];
  notas: Pick<NotaFiscal, 'numero' | 'emissao' | 'cliente' | 'situacao' | 'valor' | 'tipo'>[];
  entradas: { numeroNfe: string; importadoEm: string; status: string }[];
  pendentes: number;
  rejeitadas: number;
  estoqueBaixo: number;
}

export interface NotaFiscal {
  id: number;
  numero: string;
  serie: string;
  emissao: string;
  cliente: string;
  documentoCliente: string;
  tipo: 'NFe' | 'NFCe';
  situacao: 'Autorizada' | 'Processando' | 'Cancelada' | 'Rejeitada';
  valor: number;
  chaveAcesso: string;
  ambiente: number;
  temPdf: boolean;
  podeCancelar: boolean;
  podeCorrigir: boolean;
  bloqueioEventos: string | null;
  podeReenviar?: boolean; codigoAutorizacao?: string; motivoAutorizacao?: string; protocolo?: string;
}

export interface NotaFiscalResumo {
  emitidas: number;
  autorizadas: number;
  processando: number;
  canceladas: number;
  valorTotal: number;
}

export interface NotaFiscalFiltros {
  busca: string;
  tipo: string;
  situacao: string;
  de: string;
  ate: string;
  serie: string;
  ambiente: string;
  valorMinimo: number | null;
  valorMaximo: number | null;
}

export interface NotaFiscalListaResponse {
  pagina: number;
  tamanhoPagina: number;
  total: number;
  resumo: NotaFiscalResumo;
  notas: NotaFiscal[];
}

export interface NotaFiscalEventoResponse {
  codigo: string;
  motivo: string;
  protocolo: string;
  sequencia: number;
}

export interface Municipio {
  codigoIbge: string;
  nome: string;
  uf: string;
  origem?: 'ibge' | 'manual';
}

export interface CriarClientePayload {
  empresaId: number;
  tipoPessoa: number;
  relacionamento: number;
  nomeRazaoSocial: string;
  nomeFantasia: string | null;
  cpfCnpj: string;
  rg: string | null;
  orgaoEmissor: string | null;
  estadoCivil: string | null;
  dataNascimento: string | null;
  profissao: string | null;
  cnh: string | null;
  inscricaoEstadual: string | null;
  inscricaoMunicipal: string | null;
  indicadorIe: number;
  consumidorFinal: boolean;
  email: string | null;
  telefone: string | null;
  celular: string | null;
  clienteDesde: string | null;
  origem: string | null;
  vendedorPadrao: string | null;
  limiteCredito: number | null;
  observacao: string | null;
  ativo: boolean;
  enderecoId: number | null;
  endereco: {
    tipo: number;
    cep: string;
    logradouro: string;
    numero: string;
    complemento: string | null;
    bairro: string;
    codigoIbgeMunicipio: string;
    municipio: string;
    uf: string;
    pais: string;
    principal: boolean;
  } | null;
  contatos: Array<{
    nome: string;
    cargo: string | null;
    email: string | null;
    telefone: string | null;
    celular: string | null;
    principal: boolean;
  }>;
  dadosComerciais: {
    condicaoPagamento: string | null;
    limiteCredito: number | null;
    tabelaPreco: string | null;
    vendedorPadrao: string | null;
    origem: string | null;
    bloquearVenda: boolean;
    permiteFiado: boolean;
  };
}

export interface ClienteDetalheResponse { id: number; dados: Omit<CriarClientePayload, "dadosComerciais"> & { dadosComerciais: CriarClientePayload["dadosComerciais"] | null }; criadoEm: string; atualizadoEm?: string | null }

export interface ClienteResumoResponse {
  id: number;
  empresaId: number;
  nomeRazaoSocial: string;
  nomeFantasia: string | null;
  cpfCnpj: string;
  tipoPessoa: number;
  relacionamento: number;
  email: string | null;
  telefone: string | null;
  celular: string | null;
  ativo: boolean;
  criadoEm: string;
}

export interface FornecedorEndereco {
  id: number;
  nome: string;
  documento: string;
}

export interface CadastroEndereco {
  id: number;
  empresaId: number;
  nome: string;
  cep: string;
  logradouro: string;
  numero: string;
  complemento: string | null;
  bairro: string;
  codigoIbgeMunicipio: string;
  municipio: string;
  uf: string;
  pais: string;
  referencia: string | null;
  ativo: boolean;
  fornecedores?: FornecedorEndereco[];
}

export interface CriarCadastroEnderecoPayload {
  empresaId: number;
  nome: string;
  cep: string;
  logradouro: string;
  numero: string;
  complemento: string | null;
  bairro: string;
  codigoIbgeMunicipio: string | null;
  municipio: string;
  uf: string;
  pais: string | null;
  referencia: string | null;
  ativo: boolean;
}

export interface Categoria {
  id: number;
  tenantId: number;
  nome: string;
  descricao: string | null;
  categoriaPaiId: number | null;
  categoriaPaiNome: string | null;
  icone: string | null;
  ordem: number;
  ativo: boolean;
  criadoEm: string;
  atualizadoEm: string | null;
  subcategorias: number;
  produtos: number;
}

export interface CriarCategoriaPayload {
  tenantId: number;
  nome: string;
  descricao: string | null;
  categoriaPaiId: number | null;
  icone: string | null;
  ordem: number;
  ativo: boolean;
}

export interface Marca {
  id: number;
  tenantId: number;
  nome: string;
  codigo: string | null;
  descricao: string | null;
  logoUrl: string | null;
  site: string | null;
  observacao: string | null;
  ativo: boolean;
  criadoEm: string;
  atualizadoEm: string | null;
  produtos: number;
}

export interface CriarMarcaPayload {
  tenantId: number;
  nome: string;
  codigo: string | null;
  descricao: string | null;
  logoUrl: string | null;
  site: string | null;
  observacao: string | null;
  ativo: boolean;
}

export type AtualizarMarcaPayload = CriarMarcaPayload;

export interface DocumentoUploadResponse {
  key: string;
  url: string;
  contentType: string;
  size: number;
}

export interface EstoqueProduto {
  id: number;
  codigo: string;
  descricao: string;
  marca: string;
  categoria: string;
  estoque: number;
  minimo: number;
  valor: number;
  custo: number;
  margemPreco: number | null;
  fabricante: string;
  ncm: string;
}

export interface Produto {
  unidadeComercial?: string;
  id: number;
  empresaId: number;
  sku: number;
  codintern: number;
  codfabricante: number;
  codigoFabricante?: string | null;
  descricao: string;
  categoriaId: number;
  categoria: string;
  marcaId: number;
  marca: string;
  fabricanteId: number;
  custo: number;
  preco: number;
  estoqueMinimo: number;
  estoqueMaximo: number;
  ncm: number;
  cest: number;
  origemMercadoria: string;
  aliquotaIpi: number;
  aliquotaIcms: number;
  aliquotaMva: number;
  impostosFabricante: string;
  ativo: boolean;
}

export interface ProdutoListaResponse {
  pagina: number;
  tamanhoPagina: number;
  total: number;
  totalAtivos: number;
  totalInativos: number;
  produtos: Produto[];
}

export interface CriarProdutoPayload {
  empresaId: number;
  sku: number;
  codintern: number;
  codfabricante: number;
  descricao: string;
  categoriaId: number;
  marcaId: number;
  fabricanteId: number;
  custo: number;
  preco: number;
  estoqueMinimo: number;
  estoqueMaximo: number;
  ncm: number;
  cest: number;
  origemMercadoria: string | null;
  aliquotaIpi: number;
  aliquotaIcms: number;
  aliquotaMva: number;
  impostosFabricante: string | null;
  ativo: boolean;
}

export interface ImportarProdutosFabricanteResponse {
  fabricante: string;
  arquivo: string;
  linhasLidas: number;
  produtosCriados: number;
  produtosAtualizados: number;
  linhasIgnoradas: number;
  erros: string[];
  produtos: Produto[];
}

export interface ImportarNfeItemResponse {
  numeroItem: number;
  codigoFornecedor: string;
  ean: string | null;
  descricaoXml: string;
  ncm: string | null;
  cest: string | null;
  cfop: string | null;
  unidadeComercial: string;
  quantidadeComercial: number;
  valorUnitarioComercial: number;
  unidadeTributavel: string;
  quantidadeTributavel: number;
  valorUnitarioTributavel: number;
  valorProduto: number;
  valorFrete: number;
  valorSeguro: number;
  valorDesconto: number;
  valorOutrasDespesas: number;
  quantidadeRecebida: number;
  custoUnitario: number;
  produtoIdentificado: boolean;
  produtoId: number | null;
}

export interface ImportarNfeResponse {
  jaImportada?: boolean;
  status: string;
  entradaCompraId: number;
  chaveNfe: string;
  numeroNfe: string;
  serie: string;
  modelo: string;
  dataEmissao: string | null;
  dataEntrada: string | null;
  naturezaOperacao: string;
  fornecedorNome: string;
  fornecedorDocumento: string;
  valorProdutos: number;
  valorFrete: number;
  valorSeguro: number;
  valorDesconto: number;
  valorOutrasDespesas: number;
  valorTotal: number;
  totalItens: number;
  produtosIdentificados: number;
  produtosPendentes: number;
  itens: ImportarNfeItemResponse[];
}

export interface EntradaCompraResumo {
  entradaCompraId: number;
  numeroNfe: string;
  serie: string;
  chaveNfe: string;
  fornecedorNome: string;
  importadoEm: string;
  valorTotal: number;
  status: string;
}

export interface EmitenteFiscalData {
  cnpj?: string;
  razaoSocial: string; inscricaoEstadual: string; logradouro: string; numero: string; complemento: string | null;
  bairro: string; municipio: string; codigoMunicipio: string; uf: string; cep: string; serie: number; proximoNumero: number;
}
export interface EmitenteFiscalResponse { cnpj: string; dados: EmitenteFiscalData }
export interface DestinatarioFiscalData { inscricaoEstadual: string; indicadorIe: number; consumidorFinal: boolean; logradouro: string; numero: string; complemento: string | null; bairro: string; municipio: string; codigoMunicipio: string; uf: string; cep: string }
export interface EmitirNfePayload {
  vendaOrigemId?: number;
  csosn?: string;
  modalidadeFrete?: number; indicadorPresenca?: number;
  destinatario?: DestinatarioFiscalData;
  solicitacaoId: string; clienteId: number; ambiente: number; serie: number; natureza: string; modelo: string;
  cfop?: string; retiradaNoEstabelecimento?: boolean;
  desconto: number; frete: number; despesas: number; observacoes: string;
  itens: Array<{ produtoId: number; quantidade: number; precoUnitario: number; descontoPercentual: number; origem: string; ncm: string; unidade: string; cClassTrib?: string }>;
  pagamentos: Array<{ forma: string; valor: number }>;
  confirmacoesPix?: string[];
}
export interface EmissaoNfeResponse {
  id: number; numero: string; serie: string; chaveAcesso: string; ambiente: number;
  situacao: 'Autorizada' | 'Cancelada' | 'Processando' | 'Rejeitada'; codigo: string; motivo: string; protocolo: string; podeReenviar: boolean;
  cfop?: string | null;
}
export interface NotaFiscalEventoHistorico { id: number; tipo: string; sequencia: number; situacao: string; codigo: string; motivo: string; protocolo: string; texto: string; criadoEm: string }
