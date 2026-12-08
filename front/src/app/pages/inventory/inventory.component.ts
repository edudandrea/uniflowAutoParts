import { AlertService } from '../../core/alert.service';
import { SessionService } from '../../core/session.service';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, concatMap, from, map, of, throwError } from 'rxjs';

import { EntradaCompraResumo, EstoqueProduto, ImportarNfeResponse } from '../../core/app-models';
import { ApiService } from '../../core/api.service';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

interface InventoryMetric {
  icon: string;
  tone: 'success' | 'warning' | 'danger';
  label: string;
  value: string;
}

interface InventoryCategory {
  icon: string;
  label: string;
  total: string;
}

interface InventoryProduct extends EstoqueProduto {
  localizacao: string;
  barras: string;
  peso: string;
  imagemUrl: string;
}

type InventoryTab = 'search' | 'details' | 'conferences';

interface XmlPrecheck {
  status: 'idle' | 'valid' | 'invalid';
  message: string;
}

@Component({
  selector: 'app-inventory',
  imports: [FormsModule, AppIconComponent],
  templateUrl: './inventory.component.html',
  styleUrls: ['./inventory.component.scss', './inventory-pricing.scss', './inventory-nfe.scss'],
})
export class InventoryComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly alerts = inject(AlertService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private get tenantId(): number { return this.session.empresaId; }

  protected readonly loading = signal(false);
  protected readonly loadError = signal('');
  protected readonly showNfeImportModal = signal(false);
  protected readonly activeTab = signal<InventoryTab>('search');
  protected readonly selectedProductCode = signal('');
  protected readonly checkedProductCodes = signal<ReadonlySet<string>>(new Set());
  protected readonly searchTerm = signal('');
  protected readonly categoryFilter = signal('Todas');
  protected readonly brandFilter = signal('Todas');
  protected readonly statusFilter = signal('Todas');
  protected readonly selectedXmlFile = signal<File | null>(null);
  protected readonly importingNfe = signal(false);
  protected readonly importMessage = signal('');
  protected readonly importedNfe = signal<ImportarNfeResponse | null>(null);
  protected readonly entradasCompra = signal<EntradaCompraResumo[]>([]);
  protected readonly loadingEntradas = signal(false);
  protected readonly entradasError = signal('');
  protected readonly savingConference = signal(false);
  protected readonly conferenceError = signal('');
  protected readonly xmlPrecheck = signal<XmlPrecheck>({
    status: 'idle',
    message: 'Selecione um XML para validar a estrutura da NF-e.',
  });

  protected readonly products = signal<InventoryProduct[]>([]);
  protected readonly globalMargin = signal<number | null>(null);
  protected readonly savedMargin = signal<number | null>(null);
  protected readonly loadingMargin = signal(false);
  protected readonly savingMargin = signal(false);
  protected readonly marginError = signal('');
  protected readonly marginMessage = signal('');

  protected carregarMargem(): void {
    this.loadingMargin.set(true); this.marginError.set('');
    this.api.carregarMargemEstoque(this.tenantId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: result => { this.globalMargin.set(result.margemPreco); this.savedMargin.set(result.margemPreco); this.loadingMargin.set(false); },
      error: () => { this.loadingMargin.set(false); this.marginError.set('Não foi possível carregar a margem geral.'); },
    });
  }
  protected async salvarMargem(): Promise<void> {
    if (this.savingMargin() || this.loadingMargin() || this.marginError()) return;
    const margem = this.globalMargin();
    if (margem == null || !Number.isFinite(margem) || margem < 0 || margem > 99999.9999 ||
      Math.abs(margem * 10000 - Math.round(margem * 10000)) > 0.00001) {
      this.marginMessage.set('Informe uma margem de zero a 99.999,9999%, com até quatro casas decimais.');
      this.alerts.notify(this.marginMessage(), 'info'); return;
    }
    this.savingMargin.set(true);
    if (!await this.alerts.confirm('Recalcular o preço de todos os produtos da empresa com margem de ' + margem + '% sobre o custo? A aplicação inclui produtos fora dos filtros e novos cadastros.', 'Aplicar margem em todo o estoque?')) { this.savingMargin.set(false); return; }
    this.api.salvarMargemEstoque(this.tenantId, margem).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: result => {
        this.savedMargin.set(result.margemPreco); this.globalMargin.set(result.margemPreco); this.savingMargin.set(false);
        this.marginMessage.set('Margem geral aplicada a ' + result.produtosAtualizados + ' produto(s). Os próximos cadastros também usarão essa margem.');
        this.alerts.notify(this.marginMessage(), 'success'); this.carregarEstoque();
      },
      error: error => { this.savingMargin.set(false); this.marginMessage.set(typeof error.error === 'string' ? error.error : error.error?.detail ?? 'Não foi possível confirmar a aplicação da margem geral. Atualize o estoque e confira os preços antes de tentar novamente.'); this.alerts.notify(this.marginMessage(), 'error'); },
    });
  }

  protected readonly selectedProduct = computed(() => {
    return this.products().find((product) => product.codigo === this.selectedProductCode()) ?? this.products()[0] ?? null;
  });

  protected readonly filteredProducts = computed(() => {
    const term = this.normalize(this.searchTerm());

    return this.products().filter((product) => {
      const haystack = this.normalize(`${product.codigo} ${product.descricao} ${product.marca} ${product.categoria} ${product.fabricante} ${product.barras}`);
      const matchesTerm = !term || haystack.includes(term);
      const matchesCategory = this.categoryFilter() === 'Todas' || product.categoria === this.categoryFilter();
      const matchesBrand = this.brandFilter() === 'Todas' || product.marca === this.brandFilter();
      const matchesStatus = this.statusFilter() === 'Todas' || this.statusFor(product) === this.statusFilter();

      return matchesTerm && matchesCategory && matchesBrand && matchesStatus;
    });
  });

  protected readonly categoryOptions = computed(() => this.unique(this.products().map((product) => product.categoria)));
  protected readonly checkedVisibleCount = computed(() =>
    this.filteredProducts().filter((product) => this.checkedProductCodes().has(product.codigo)).length,
  );
  protected readonly allVisibleChecked = computed(() =>
    this.filteredProducts().length > 0 && this.checkedVisibleCount() === this.filteredProducts().length,
  );
  protected readonly someVisibleChecked = computed(() =>
    this.checkedVisibleCount() > 0 && !this.allVisibleChecked(),
  );
  protected readonly brandOptions = computed(() => this.unique(this.products().map((product) => product.marca)));

  protected readonly metrics = computed<InventoryMetric[]>(() => {
    const products = this.products();
    const totalItems = products.reduce((total, product) => total + product.estoque, 0);
    const stockValue = products.reduce((total, product) => total + product.estoque * product.custo, 0);
    const lowStock = products.filter((product) => product.estoque > 0 && product.estoque <= product.minimo).length;
    const noStock = products.filter((product) => product.estoque <= 0).length;

    return [
      { icon: 'package', tone: 'success', label: 'Total de itens', value: this.formatNumber(totalItems) },
      { icon: 'coins', tone: 'success', label: 'Valor em estoque', value: this.formatCurrency(stockValue) },
      { icon: 'triangle-alert', tone: 'warning', label: 'Itens com estoque baixo', value: String(lowStock) },
      { icon: 'boxes', tone: 'danger', label: 'Itens sem estoque', value: String(noStock) },
    ];
  });

  protected readonly categories = computed<InventoryCategory[]>(() => {
    const counts = new Map<string, number>();
    this.products().forEach((product) => counts.set(product.categoria, (counts.get(product.categoria) ?? 0) + 1));

    return Array.from(counts.entries()).map(([label, total]) => ({ icon: 'tags', label, total: `${total} itens` }));
  });

  ngOnInit(): void {
    this.carregarEstoque(); this.carregarMargem();
  }

  protected carregarEstoque(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set('');
    this.api.listarEstoque(this.tenantId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (products) => {
        this.products.set(products.map((product) => ({
          ...product,
          localizacao: '',
          barras: '',
          peso: '',
          imagemUrl: '',
        })));
        this.checkedProductCodes.set(new Set());
        this.loading.set(false);
      },
      error: () => {
        this.products.set([]);
        this.loadError.set('Nao foi possivel carregar o estoque. Tente novamente.');
        this.loading.set(false);
      },
    });
  }

  protected abrirNovoProduto(): void {
    void this.router.navigate(['/app/produtos']);
  }

  protected abrirImportacaoNfe(): void {
    this.conferenceError.set('');
    this.selectedXmlFile.set(null);
    this.importedNfe.set(null);
    this.importMessage.set('');
    this.xmlPrecheck.set({
      status: 'idle',
      message: 'Selecione um XML para validar a estrutura da NF-e.',
    });
    this.showNfeImportModal.set(true);
  }

  protected fecharImportacaoNfe(): void {
    if (this.importingNfe() || this.savingConference()) return;
    this.showNfeImportModal.set(false);
  }

  protected abrirConferencias(): void {
    this.activeTab.set('conferences');
    this.carregarEntradas();
  }

  protected carregarEntradas(): void {
    this.loadingEntradas.set(true);
    this.entradasError.set('');
    this.api.listarEntradasCompra(this.tenantId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (entradas) => { this.entradasCompra.set(entradas); this.loadingEntradas.set(false); },
      error: () => { this.entradasError.set('Não foi possível carregar as notas importadas.'); this.loadingEntradas.set(false); },
    });
  }

  protected conferirEntrada(id: number): void {
    if (this.importingNfe() || this.savingConference()) return;
    this.selectedXmlFile.set(null);
    this.importedNfe.set(null);
    this.importMessage.set('Carregando conferência...');
    this.conferenceError.set('');
    this.showNfeImportModal.set(true);
    this.importingNfe.set(true);
    this.api.obterEntradaCompra(this.tenantId, id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (nota) => { this.importedNfe.set(nota); this.importMessage.set(''); this.importingNfe.set(false); },
      error: () => { this.conferenceError.set('Não foi possível abrir a conferência. Tente novamente pela lista de notas.'); this.importMessage.set(''); this.importingNfe.set(false); },
    });
  }

  protected alterarItem(numeroItem: number, campo: 'produtoId' | 'quantidadeRecebida', valor: number | null): void {
    this.importedNfe.update(nota => {
      if (!nota || nota.status === 'Conferida') return nota;
      const itens = nota.itens.map(item => item.numeroItem === numeroItem
        ? { ...item, [campo]: valor, produtoIdentificado: campo === 'produtoId' ? valor !== null : item.produtoIdentificado }
        : item);
      const produtosIdentificados = itens.filter(item => item.produtoIdentificado).length;
      return { ...nota, itens, produtosIdentificados, produtosPendentes: itens.length - produtosIdentificados };
    });
    this.importMessage.set('Alterações pendentes. Salve a conferência antes de fechar.');
  }

  protected salvarConferencia(concluir: boolean): void {
    const nota = this.importedNfe();
    if (!nota || this.savingConference() || nota.status === 'Conferida') return;
    this.conferenceError.set('');
    if (nota.itens.some(item => item.quantidadeRecebida == null || !Number.isFinite(item.quantidadeRecebida) || item.quantidadeRecebida < 0)) {
      this.conferenceError.set('Informe uma quantidade recebida válida para cada item.');
      return;
    }
    this.savingConference.set(true);
    this.api.salvarConferenciaNfe(this.tenantId, nota.entradaCompraId, nota.itens.map(item => ({
      numeroItem: item.numeroItem, produtoId: item.produtoId, quantidadeRecebida: item.quantidadeRecebida,
    })), concluir).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (salva) => {
        this.importedNfe.set(salva);
        this.importMessage.set(concluir ? 'Conferência concluída.' : 'Conferência salva. Você pode retomá-la pela opção Conferir NF-e.');
        this.savingConference.set(false);
        this.carregarEstoque();
        if (this.activeTab() === 'conferences') this.carregarEntradas();
      },
      error: (error) => {
        this.conferenceError.set(this.mensagemErro(error, 'Não foi possível salvar a conferência.'));
        this.savingConference.set(false);
      },
    });
  }

  protected cadastrarProdutosPendentes(): void {
    const nota = this.importedNfe();
    if (!nota || this.savingConference() || nota.status === 'Conferida') return;
    this.savingConference.set(true);
    this.conferenceError.set('');
    // Salva primeiro as quantidades e os vinculos editados na conferencia.
    this.api.salvarConferenciaNfe(this.tenantId, nota.entradaCompraId, nota.itens.map(item => ({
      numeroItem: item.numeroItem, produtoId: item.produtoId, quantidadeRecebida: item.quantidadeRecebida,
    })), false).pipe(
      concatMap(() => this.api.cadastrarProdutosNfe(this.tenantId, nota.entradaCompraId)),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: (salva) => {
        this.importedNfe.set(salva);
        this.importMessage.set(salva.produtosPendentes > 0
          ? 'Há produtos com mais de um cadastro correspondente. Selecione o produto correto na lista.'
          : 'Produtos cadastrados e associados. Revise os itens antes de concluir a conferência.');
        this.savingConference.set(false);
        this.carregarEstoque();
      },
      error: () => { this.conferenceError.set('Não foi possível cadastrar os produtos. Tente novamente.'); this.savingConference.set(false); },
    });
  }

  protected async selecionarXml(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.selectedXmlFile.set(file);
    this.importMessage.set('');
    this.importedNfe.set(null);

    if (!file) {
      this.xmlPrecheck.set({
        status: 'idle',
        message: 'Selecione um XML para validar a estrutura da NF-e.',
      });
      return;
    }

    this.xmlPrecheck.set(await this.validarXmlSelecionado(file));
  }

  protected importarXmlNfe(): void {
    if (this.importingNfe() || this.savingConference()) return;
    this.conferenceError.set('');
    const file = this.selectedXmlFile();
    if (!file) {
      this.importMessage.set('Selecione o XML autorizado da NF-e de compra.');
      return;
    }

    if (this.xmlPrecheck().status === 'invalid') {
      this.importMessage.set(this.xmlPrecheck().message);
      return;
    }

    this.importingNfe.set(true);
    this.importMessage.set('');
    this.importedNfe.set(null);

    this.api.importarXmlNfeCompra(this.tenantId, file).pipe(
      catchError(error => error.status === 409 && error.error?.entradaCompraId
        ? this.api.obterEntradaCompra(this.tenantId, error.error.entradaCompraId).pipe(
          map(nota => ({ ...nota, jaImportada: true })),
        )
        : throwError(() => error)),
      concatMap(nota => nota.jaImportada ? this.confirmarAtualizacaoCadastro(nota) : of({ nota, atualizados: null })),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: ({ nota, atualizados }) => {
        this.importedNfe.set(nota);
        this.importingNfe.set(false);
        if (!nota.jaImportada) {
          this.importMessage.set('NF-e importada. As quantidades dos produtos associados foram lançadas no estoque. Confira os itens recebidos.');
          this.carregarEstoque();
          if (this.activeTab() === 'conferences') this.carregarEntradas();
        } else if (atualizados === null) {
          this.importMessage.set('Este XML já foi importado. A atualização do cadastro foi cancelada.');
        } else {
          this.importMessage.set(atualizados > 0
            ? `Códigos preenchidos em ${atualizados} produto(s). O saldo foi preservado.`
            : 'Nenhum código a preencher nos produtos vinculados. O saldo foi preservado.');
          if (atualizados > 0) this.carregarEstoque();
        }
      },
      error: (error) => {
        this.importingNfe.set(false);
        this.conferenceError.set(this.mensagemErro(error, 'Não foi possível processar o XML da NF-e. Tente novamente.'));
      },
    });
  }

  private confirmarAtualizacaoCadastro(nota: ImportarNfeResponse) {
    return from(this.alerts.confirm(
      'Deseja preencher os códigos que faltam nos produtos vinculados usando as referências do XML? O saldo de estoque será preservado.',
      'Este XML já foi importado',
    )).pipe(concatMap(confirmado => confirmado
      ? this.api.atualizarCadastroProdutosNfe(this.tenantId, nota.entradaCompraId).pipe(
        map(resultado => ({ nota, atualizados: resultado.produtosAtualizados })),
      )
      : of({ nota, atualizados: null })));
  }

  protected selecionarProduto(codigo: string): void {
    this.selectedProductCode.set(codigo);
    this.activeTab.set('details');
  }

  private mensagemErro(error: { error?: unknown }, padrao: string): string {
    const body = error.error;
    if (typeof body === 'string' && body.trim()) return body;
    if (body && typeof body === 'object') {
      const detalhes = body as Record<string, unknown>;
      for (const campo of ['message', 'detail', 'title']) {
        if (typeof detalhes[campo] === 'string' && detalhes[campo]) return detalhes[campo] as string;
      }
    }
    return padrao;
  }

  protected marcarProduto(codigo: string, checked: boolean): void {
    this.checkedProductCodes.update((current) => {
      const next = new Set(current);
      if (checked) next.add(codigo);
      else next.delete(codigo);
      return next;
    });
  }

  protected marcarTodosVisiveis(checked: boolean): void {
    this.checkedProductCodes.update((current) => {
      const next = new Set(current);
      for (const product of this.filteredProducts()) {
        if (checked) next.add(product.codigo);
        else next.delete(product.codigo);
      }
      return next;
    });
  }

  protected voltarPesquisa(): void {
    this.activeTab.set('search');
  }

  protected limparFiltros(): void {
    this.searchTerm.set('');
    this.categoryFilter.set('Todas');
    this.brandFilter.set('Todas');
    this.statusFilter.set('Todas');
  }

  protected statusFor(product: InventoryProduct): 'Sem estoque' | 'Estoque baixo' | 'Em estoque' {
    if (product.estoque <= 0) {
      return 'Sem estoque';
    }

    if (product.estoque <= product.minimo) {
      return 'Estoque baixo';
    }

    return 'Em estoque';
  }

  protected statusClass(product: InventoryProduct): string {
    const status = this.statusFor(product);
    return status === 'Em estoque' ? 'ok' : status === 'Estoque baixo' ? 'low' : 'empty';
  }

  protected formatCurrency(value: number): string {
    return value.toLocaleString('pt-BR', { style: 'currency', currency: 'BRL' });
  }

  protected formatNumber(value: number): string {
    return value.toLocaleString('pt-BR');
  }

  protected formatDate(value: string | null): string {
    if (!value) {
      return '-';
    }

    return new Date(value).toLocaleDateString('pt-BR');
  }

  private unique(values: string[]): string[] {
    return [...new Set(values)].sort((a, b) => a.localeCompare(b));
  }

  private normalize(value: string): string {
    return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
  }

  private async validarXmlSelecionado(file: File): Promise<XmlPrecheck> {
    try {
      const content = await file.text();
      const document = new DOMParser().parseFromString(content, 'application/xml');

      if (document.querySelector('parsererror')) {
        return {
          status: 'invalid',
          message: 'O arquivo selecionado nao e um XML valido.',
        };
      }

      const elements = Array.from(document.getElementsByTagName('*'));
      const byName = (name: string) => elements.find((element) => element.localName === name);
      const allByName = (name: string) => elements.filter((element) => element.localName === name);
      const infNfe = byName('infNFe');

      if (!byName('NFe') || !infNfe) {
        return {
          status: 'invalid',
          message: 'Este XML nao e uma NF-e. Notas de servico ou outros documentos nao entram pelo estoque.',
        };
      }

      const modelo = byName('mod')?.textContent?.trim();
      if (modelo !== '55') {
        return {
          status: 'invalid',
          message: 'Somente NF-e modelo 55 de compra de itens pode ser importada no estoque.',
        };
      }

      const possuiItensProduto = allByName('det').some((det) => {
        return Array.from(det.children).some((child) => child.localName === 'prod');
      });

      if (!possuiItensProduto) {
        return {
          status: 'invalid',
          message: 'A nota fiscal selecionada nao possui itens de produto para entrada em estoque.',
        };
      }

      const numero = byName('nNF')?.textContent?.trim();
      const serie = byName('serie')?.textContent?.trim();

      return {
        status: 'valid',
        message: `NF-e ${numero || '-'}${serie ? `/${serie}` : ''} com itens de produto encontrada.`,
      };
    } catch {
      return {
        status: 'invalid',
        message: 'Nao foi possivel ler o XML selecionado.',
      };
    }
  }
}
