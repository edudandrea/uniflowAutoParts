import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { environment } from '../../environments/environment';
import { FiscalCertificateStatus, FiscalTaxSettings, FiscalEnvironment, FiscalEnvironmentSettings } from './fiscal-certificate.service';
import { C6Configuration, C6Product, PaymentMethod, PixConfirmation, PixQr } from './payment.models';

import {
  DestinatarioFiscalData, EmitenteFiscalData, EmitenteFiscalResponse, EmitirNfePayload, EmissaoNfeResponse, NotaFiscalEventoHistorico,
  Categoria,
  DashboardResumo,
  ContasPagarResumo,
  ContasReceberResumo,
  FinanceiroResumo,
  ReferenciaCaixa,
  DocumentoFinanceiro,
  EstoqueProduto,
  EntradaCompraResumo,
  CadastroEndereco,
  ClienteResumoResponse, ClienteDetalheResponse,
  CriarCadastroEnderecoPayload,
  CriarCategoriaPayload,
  CriarClientePayload,
  CriarMarcaPayload,
  AtualizarMarcaPayload,
  CriarProdutoPayload,
  DocumentoUploadResponse,
  ImportarProdutosFabricanteResponse,
  ImportarNfeResponse,
  Marca,
  Municipio,
  Produto,
  ProdutoListaResponse,
  NotaFiscalFiltros,
  NotaFiscalListaResponse,
  NotaFiscalEventoResponse,
} from './app-models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = environment.apiUrl;

  listarFormasPagamento() {
    return this.http.get<PaymentMethod[]>(`${this.apiUrl}/formas-pagamento`);
  }

  salvarFormaPagamento(method: PaymentMethod) {
    return this.http.put<PaymentMethod>(`${this.apiUrl}/formas-pagamento/${method.tipo}`, method);
  }

  consultarIntegracaoC6(produto: C6Product) {
    return this.http.get<C6Configuration>(`${this.apiUrl}/formas-pagamento/c6/${produto}`);
  }

  salvarIntegracaoC6(produto: C6Product, configuracao: FormData) {
    return this.http.put<C6Configuration>(`${this.apiUrl}/formas-pagamento/c6/${produto}`, configuracao);
  }

  gerarQrPix(pagamentoId: string, valor: number) {
    return this.http.get<PixQr>(`${this.apiUrl}/formas-pagamento/pix/qrcode`, { params: { pagamentoId, valor } });
  }

  confirmarPix(payload: PixConfirmation) {
    return this.http.post<void>(`${this.apiUrl}/formas-pagamento/pix/confirmacoes`, payload);
  }

  carregarDashboard(empresaId: number, de: string, ate: string) {
    return this.http.get<DashboardResumo>(`${this.apiUrl}/dashboard`, { params: { empresaId, de, ate } });
  }

  carregarFinanceiro(empresaId: number, mes: string) {
    return this.http.get<FinanceiroResumo>(`${this.apiUrl}/financeiro/resumo`, { params: { empresaId, mes } });
  }

  carregarReferenciaCaixa(empresaId: number, de: string, ate: string) {
    return this.http.get<ReferenciaCaixa>(`${this.apiUrl}/financeiro/caixa/referencia-fiscal`, { params: { empresaId, de, ate } });
  }

  carregarReferenciaMovimentacoes(empresaId: number, de: string, ate: string) {
    return this.http.get<{ documentos: DocumentoFinanceiro[] }>(
      `${this.apiUrl}/financeiro/movimentacoes/referencia-fiscal`, { params: { empresaId, de, ate } });
  }

  listarContasPagar(empresaId: number, de: string, ate: string) {
    return this.http.get<ContasPagarResumo>(`${this.apiUrl}/financeiro/contas-a-pagar`, { params: this.filtrosTitulos(empresaId, de, ate) });
  }

  listarContasReceber(empresaId: number, de: string, ate: string) {
    return this.http.get<ContasReceberResumo>(`${this.apiUrl}/financeiro/contas-a-receber`, { params: this.filtrosTitulos(empresaId, de, ate) });
  }

  private filtrosTitulos(empresaId: number, de: string, ate: string) {
    const params: Record<string, string | number> = { empresaId };
    if (de) params['de'] = de;
    if (ate) params['ate'] = ate;
    return params;
  }

  listarNotasFiscais(empresaId: number, pagina: number, filtros: NotaFiscalFiltros) {
    const params: Record<string, string | number> = { empresaId, pagina };
    for (const [key, value] of Object.entries(filtros)) {
      if (value !== '' && value !== null) params[key] = value;
    }
    return this.http.get<NotaFiscalListaResponse>(`${this.apiUrl}/notas-fiscais`, { params });
  }

  baixarNotaFiscal(empresaId: number, id: number, formato: 'pdf' | 'xml') {
    return this.http.get(`${this.apiUrl}/notas-fiscais/${id}/${formato}`, {
      params: { empresaId }, responseType: 'blob',
    });
  }

  registrarEventoFiscal(empresaId: number, id: number, acao: 'cancelar' | 'carta-correcao', texto: string, confirmarNaoCirculacao = false) {
    return this.http.post<NotaFiscalEventoResponse>(`${this.apiUrl}/notas-fiscais/${id}/${acao}`, {
      texto, confirmarNaoCirculacao,
    }, { params: { empresaId } });
  }

  importarNotaFiscal(empresaId: number, xml: File, pdf: File | null) {
    const form = new FormData();
    form.append('empresaId', String(empresaId));
    form.append('xml', xml);
    if (pdf) form.append('pdf', pdf);
    return this.http.post<{ id: number }>(`${this.apiUrl}/notas-fiscais/importar`, form);
  }

  consultarNotaFiscal(empresaId: number, id: number) {
    return this.http.post<{ codigo: string; motivo: string; situacao: string; pendente: boolean }>(
      `${this.apiUrl}/notas-fiscais/${id}/consultar`,
      {}, { params: { empresaId } },
    );
  }

  carregarDestinatarioFiscal(id: number) { return this.http.get<DestinatarioFiscalData>(`${this.apiUrl}/fiscal/destinatario/${id}`, { headers: { 'Cache-Control': 'no-cache' } }); }
  carregarEmitenteFiscal() { return this.http.get<EmitenteFiscalResponse>(`${this.apiUrl}/fiscal/emitente`); }
  salvarEmitenteFiscal(dados: EmitenteFiscalData) { return this.http.put<EmitenteFiscalResponse>(`${this.apiUrl}/fiscal/emitente`, dados); }
  emitirNfe(payload: EmitirNfePayload) {
    return this.http.post<EmissaoNfeResponse>(`${this.apiUrl}/notas-fiscais/emitir`, payload);
  }
  consultarAutorizacao(id: number, reenviar = false) {
    return this.http.post<EmissaoNfeResponse>(`${this.apiUrl}/notas-fiscais/${id}/autorizacao/${reenviar ? 'reenviar' : 'consultar'}`, {});
  }
  listarEventosFiscais(empresaId: number, id: number) { return this.http.get<NotaFiscalEventoHistorico[]>(`${this.apiUrl}/notas-fiscais/${id}/eventos`, { params: { empresaId } }); }
  baixarEventoFiscal(empresaId: number, id: number, eventoId: number) { return this.http.get(`${this.apiUrl}/notas-fiscais/${id}/eventos/${eventoId}/xml`, { params: { empresaId }, responseType: 'blob' }); }
  carregarAmbienteFiscal() {
    return this.http.get<FiscalEnvironmentSettings>(`${this.apiUrl}/fiscal/ambiente`);
  }

  salvarAmbienteFiscal(environment: FiscalEnvironment) {
    return this.http.put<FiscalEnvironmentSettings>(`${this.apiUrl}/fiscal/ambiente`, { environment });
  }
  carregarCertificado() {
    return this.http.get<FiscalCertificateStatus | null>(`${this.apiUrl}/fiscal/certificado`);
  }
  salvarCertificado(arquivo: File, password: string) {
    const form = new FormData();
    form.append('arquivo', arquivo);
    form.append('password', password);
    return this.http.put<FiscalCertificateStatus>(`${this.apiUrl}/fiscal/certificado`, form);
  }
  removerCertificado() {
    return this.http.delete<void>(`${this.apiUrl}/fiscal/certificado`);
  }

  carregarTributacao() {
    return this.http.get<FiscalTaxSettings | null>(`${this.apiUrl}/fiscal/tributacao`);
  }

  salvarTributacao(settings: FiscalTaxSettings) {
    return this.http.put<FiscalTaxSettings>(`${this.apiUrl}/fiscal/tributacao`, settings);
  }

  consultarStatusSefaz() {
    return this.http.post<{ codigo: string; motivo: string; ambiente: FiscalEnvironment }>(`${this.apiUrl}/fiscal/sefaz/status`, {});
  }

  listarEstoque(empresaId: number) {
    return this.http.get<EstoqueProduto[]>(`${this.apiUrl}/estoque`, { params: { empresaId } });
  }

  carregarMargemEstoque(empresaId: number) {
    return this.http.get<{ margemPreco: number | null }>(this.apiUrl + '/estoque/margem', { params: { empresaId } });
  }
  salvarMargemEstoque(empresaId: number, margemPreco: number) {
    return this.http.put<{ margemPreco: number; produtosAtualizados: number }>(this.apiUrl + '/estoque/margem', { margemPreco }, { params: { empresaId } });
  }
  criarCliente(payload: CriarClientePayload) {
    return this.http.post<ClienteResumoResponse>(`${this.apiUrl}/clientes`, payload);
  }

  obterCliente(empresaId: number, id: number) { return this.http.get<ClienteDetalheResponse>(`${this.apiUrl}/clientes/${id}`, { params: { empresaId } }); }
  atualizarCliente(id: number, payload: CriarClientePayload) { return this.http.put<ClienteResumoResponse>(`${this.apiUrl}/clientes/${id}`, payload); }

  listarClientes(empresaId: number) {
    return this.http.get<ClienteResumoResponse[]>(`${this.apiUrl}/clientes`, { params: { empresaId } });
  }

  listarEnderecos(empresaId: number, busca = '') {
    return this.http.get<CadastroEndereco[]>(`${this.apiUrl}/enderecos`, {
      params: { empresaId, busca },
    });
  }

  listarMunicipios() {
    return this.http.get<Municipio[]>(`${this.apiUrl}/municipios`);
  }

  criarMunicipio(municipio: Municipio) {
    return this.http.post<Municipio>(`${this.apiUrl}/municipios`, municipio);
  }

  criarEndereco(payload: CriarCadastroEnderecoPayload) {
    return this.http.post<CadastroEndereco>(`${this.apiUrl}/enderecos`, payload);
  }

  atualizarEndereco(id: number, payload: CriarCadastroEnderecoPayload) {
    return this.http.put<CadastroEndereco>(`${this.apiUrl}/enderecos/${id}`, payload);
  }

  listarCategorias(tenantId: number, incluirInativas = false) {
    return this.http.get<Categoria[]>(`${this.apiUrl}/categorias`, {
      params: { tenantId, incluirInativas },
    });
  }

  criarCategoria(payload: CriarCategoriaPayload) {
    return this.http.post<Categoria>(`${this.apiUrl}/categorias`, payload);
  }

  listarMarcas(tenantId: number, incluirInativas = false) {
    return this.http.get<Marca[]>(`${this.apiUrl}/marcas`, {
      params: { tenantId, incluirInativas },
    });
  }

  criarMarca(payload: CriarMarcaPayload) {
    return this.http.post<Marca>(`${this.apiUrl}/marcas`, payload);
  }

  atualizarMarca(id: number, payload: AtualizarMarcaPayload) {
    return this.http.put<Marca>(`${this.apiUrl}/marcas/${id}`, payload);
  }

  enviarLogoMarca(tenantId: number, arquivo: File) {
    const formData = new FormData();
    formData.append('arquivo', arquivo);

    return this.http.post<DocumentoUploadResponse>(`${this.apiUrl}/documentos/empresas/${tenantId}/marcas/logos`, formData);
  }

  listarProdutos(empresaId: number, pagina = 1, tamanhoPagina = 50, busca = '') {
    return this.http.get<ProdutoListaResponse>(`${this.apiUrl}/produtos`, {
      params: { empresaId, pagina, tamanhoPagina, busca },
    });
  }

  criarProduto(payload: CriarProdutoPayload) {
    return this.http.post<Produto>(`${this.apiUrl}/produtos`, payload);
  }

  importarProdutosFabricante(empresaId: number, fabricante: string, atualizarPrecos: boolean, arquivo: File) {
    const formData = new FormData();
    formData.append('empresaId', String(empresaId));
    formData.append('fabricante', fabricante);
    formData.append('atualizarPrecos', String(atualizarPrecos));
    formData.append('arquivo', arquivo);

    return this.http.post<ImportarProdutosFabricanteResponse>(`${this.apiUrl}/produtos/importar-fabricante`, formData);
  }

  importarXmlNfeCompra(tenantId: number, arquivo: File) {
    const formData = new FormData();
    formData.append('tenantId', String(tenantId));
    formData.append('arquivo', arquivo);

    return this.http.post<ImportarNfeResponse>(`${this.apiUrl}/estoque/importar-nfe`, formData);
  }

  listarEntradasCompra(tenantId: number) {
    return this.http.get<EntradaCompraResumo[]>(`${this.apiUrl}/estoque/entradas`, { params: { tenantId } });
  }

  obterEntradaCompra(tenantId: number, id: number) {
    return this.http.get<ImportarNfeResponse>(`${this.apiUrl}/estoque/entradas/${id}`, { params: { tenantId } });
  }

  cadastrarProdutosNfe(tenantId: number, id: number) {
    return this.http.post<ImportarNfeResponse>(`${this.apiUrl}/estoque/entradas/${id}/produtos`, {}, { params: { tenantId } });
  }

  atualizarCadastroProdutosNfe(tenantId: number, id: number) {
    return this.http.put<{ produtosAtualizados: number }>(`${this.apiUrl}/estoque/entradas/${id}/cadastro-produtos`,
      {}, { params: { tenantId } });
  }

  salvarConferenciaNfe(tenantId: number, id: number,
    itens: { numeroItem: number; produtoId: number | null; quantidadeRecebida: number }[], concluir: boolean) {
    return this.http.put<ImportarNfeResponse>(`${this.apiUrl}/estoque/entradas/${id}/conferencia`,
      { itens, concluir }, { params: { tenantId } });
  }
}
