import { Component, computed, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { map, of, switchMap } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { CadastroEndereco, CriarCadastroEnderecoPayload } from '../../core/app-models';
import { downloadCsv } from '../../core/csv-download';
import { SessionService } from '../../core/session.service';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

const tipos = ['Matriz', 'Entrega', 'Cobrança', 'Centro de Distribuição', 'Não informado'];
const usos = [
  { campo: 'enderecoPrincipal', texto: 'Endereço principal', icon: 'star' },
  { campo: 'recebimentoMercadorias', texto: 'Recebimento de mercadorias', icon: 'truck' },
  { campo: 'entrega', texto: 'Entrega', icon: 'boxes' },
  { campo: 'correspondencias', texto: 'Correspondências', icon: 'mail' },
] as const;
const ufsBrasil = 'AC AL AP AM BA CE DF ES GO MA MT MS MG PA PB PR PE PI RJ RN RS RO RR SC SP SE TO'.split(' ').sort();
const filtrosIniciais = { busca: '', fornecedor: '', tipo: '', uf: '', status: '', cidade: '', principal: '' };

function normalizar(texto: string): string {
  return texto.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('pt-BR');
}

function lerReferencia(endereco: CadastroEndereco) {
  const referencia = endereco.referencia ?? '';
  const [linha, ...observacoes] = referencia.split(/\r?\n/);
  const [cabecalho, ...marcadores] = linha.split(' | ').map(normalizar);
  const tipoGravado = tipos.find(tipo => normalizar(tipo) === cabecalho);
  const codificado = !!tipoGravado && marcadores.every(marcador => usos.some(uso => normalizar(uso.texto) === marcador));
  const texto = normalizar(referencia);
  const nome = normalizar(endereco.nome);
  const tipo = (codificado ? tipoGravado : tipos.find(item => normalizar(item) === nome) ??
    tipos.slice(0, 4).find(item => texto.includes(normalizar(item)))) ?? 'Não informado';
  const temUso = (uso: typeof usos[number]) => codificado
    ? marcadores.includes(normalizar(uso.texto))
    : texto.includes(normalizar(uso.texto));

  return {
    tipo,
    observacoes: codificado ? observacoes.join('\n') : referencia,
    enderecoPrincipal: temUso(usos[0]) || (!codificado && (nome.includes('matriz') || texto.includes('principal'))),
    recebimentoMercadorias: temUso(usos[1]),
    entrega: temUso(usos[2]) || (!codificado && tipo === 'Entrega'),
    correspondencias: temUso(usos[3]),
  };
}

@Component({
  selector: 'app-addresses',
  imports: [ReactiveFormsModule, AppIconComponent],
  templateUrl: './addresses.component.html',
  styleUrl: './addresses.component.scss',
})
export class AddressesComponent {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('addressDialog');
  private readonly enderecos = signal<CadastroEndereco[]>([]);
  protected readonly carregando = signal(true);
  protected readonly erro = signal('');
  protected readonly salvando = signal(false);
  protected readonly erroCadastro = signal('');
  protected readonly mensagem = signal('');
  protected readonly editando = signal<CadastroEndereco | null>(null);
  protected readonly detalhes = signal<CadastroEndereco | null>(null);
  protected readonly maisFiltros = signal(false);
  protected readonly filtros = signal(filtrosIniciais);
  protected readonly crescente = signal(true);
  protected readonly selecionados = signal(new Set<number>());
  protected readonly pagina = signal(1);
  protected readonly tamanho = signal(10);
  protected readonly tipos = tipos;
  protected readonly usos = usos;
  protected readonly ufsBrasil = ufsBrasil;
  protected readonly numero = new Intl.NumberFormat('pt-BR');

  protected readonly registros = computed(() => this.enderecos().map(endereco => ({
    ...endereco,
    ...lerReferencia(endereco),
    fornecedores: endereco.fornecedores ?? [],
  })));
  protected readonly metrics = computed(() => {
    const registros = this.registros();
    return [
      { icon: 'map-pin', label: 'Total de endereços', value: registros.length },
      { icon: 'star', label: 'Endereços principais', value: registros.filter(e => e.enderecoPrincipal).length },
      { icon: 'truck', label: 'Endereços de entrega', value: registros.filter(e => e.tipo === 'Entrega').length },
      { icon: 'receipt', label: 'Endereços de cobrança', value: registros.filter(e => e.tipo === 'Cobrança').length },
    ];
  });

  protected readonly fornecedores = computed(() =>
    [...new Map(this.registros().flatMap(e => e.fornecedores).map(f => [f.id, f])).values()]
      .sort((a, b) => a.nome.localeCompare(b.nome, 'pt-BR')));
  protected readonly cidades = computed(() =>
    [...new Set(this.registros().map(e => e.municipio).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'pt-BR')));
  protected readonly ufs = computed(() => [...new Set(this.registros().map(e => e.uf).filter(Boolean))].sort());
  protected readonly filtrosAtivos = computed(() => Object.values(this.filtros()).some(Boolean));
  protected readonly enderecosFiltrados = computed(() => {
    const { busca, fornecedor, tipo, uf, status, cidade, principal } = this.filtros();
    const termo = normalizar(busca.trim());
    const digitos = termo.replace(/\D/g, '');
    const buscaNumerica = !!digitos && /^[\d.\s/-]+$/.test(termo);
    const sinal = this.crescente() ? 1 : -1;

    return this.registros().filter(e =>
      (!fornecedor || e.fornecedores.some(f => String(f.id) === fornecedor)) &&
      (!tipo || e.tipo === tipo) &&
      (!uf || e.uf === uf) &&
      (!status || e.ativo === (status === 'ativo')) &&
      (!cidade || e.municipio === cidade) &&
      (!principal || e.enderecoPrincipal === (principal === 'sim')) &&
      (!termo || normalizar([e.nome, e.logradouro, e.numero, e.bairro, e.municipio, e.uf,
        ...e.fornecedores.map(f => f.nome)].join(' ')).includes(termo) ||
        (buscaNumerica && (e.cep.replace(/\D/g, '').includes(digitos) ||
          e.fornecedores.some(f => f.documento.replace(/\D/g, '').includes(digitos))))),
    ).sort((a, b) => sinal * (a.fornecedores[0]?.nome ?? a.nome)
      .localeCompare(b.fornecedores[0]?.nome ?? b.nome, 'pt-BR') || a.id - b.id);
  });
  protected readonly totalPaginas = computed(() => Math.max(1, Math.ceil(this.enderecosFiltrados().length / this.tamanho())));
  protected readonly inicio = computed(() => (this.pagina() - 1) * this.tamanho());
  protected readonly visiveis = computed(() => this.enderecosFiltrados().slice(this.inicio(), this.inicio() + this.tamanho()));
  protected readonly paginas = computed(() => {
    const total = this.totalPaginas();
    const inicio = Math.max(1, Math.min(this.pagina() - 2, total - 4));
    return Array.from({ length: Math.min(total, 5) }, (_, i) => inicio + i);
  });
  protected readonly selecionadosNestaPagina = computed(() =>
    this.visiveis().filter(e => this.selecionados().has(e.id)).length);

  protected readonly enderecoForm = inject(FormBuilder).nonNullable.group({
    tipoEndereco: ['', Validators.required],
    nome: ['', Validators.maxLength(140)],
    cep: ['', [Validators.required, Validators.pattern(/^\d{5}-?\d{3}$/)]],
    logradouro: ['', [Validators.required, Validators.maxLength(180)]],
    numero: ['', [Validators.required, Validators.maxLength(24)]],
    complemento: [''],
    bairro: ['', [Validators.required, Validators.maxLength(120)]],
    municipio: ['', [Validators.required, Validators.maxLength(120)]],
    uf: ['RS', Validators.required],
    pais: ['Brasil'],
    referencia: [''],
    enderecoPrincipal: [true],
    recebimentoMercadorias: [false],
    entrega: [true],
    correspondencias: [false],
    ativo: [true],
  });

  constructor() {
    this.carregarEnderecos();
  }

  protected carregarEnderecos(): void {
    this.carregando.set(true);
    this.erro.set('');
    this.api.listarEnderecos(this.session.empresaId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: enderecos => {
        this.enderecos.set(enderecos);
        this.carregando.set(false);
      },
      error: () => {
        this.erro.set('Não foi possível carregar os endereços.');
        this.carregando.set(false);
      },
    });
  }

  protected alterarFiltro(campo: keyof typeof filtrosIniciais, valor: string): void {
    this.filtros.update(filtros => ({ ...filtros, [campo]: valor }));
    this.pagina.set(1);
    this.selecionados.set(new Set());
  }

  protected alternarFiltros(): void {
    this.maisFiltros.update(aberto => !aberto);
  }

  protected limparFiltros(): void {
    this.filtros.set(filtrosIniciais);
    this.pagina.set(1);
    this.selecionados.set(new Set());
  }

  protected alternarOrdem(): void {
    this.crescente.update(crescente => !crescente);
    this.pagina.set(1);
  }

  protected alterarTamanho(tamanho: number): void {
    this.tamanho.set(tamanho);
    this.pagina.set(1);
  }

  protected marcar(ids: number[], checked: boolean): void {
    this.selecionados.update(selecionados => {
      const atual = new Set(selecionados);
      for (const id of ids) {
        if (checked) atual.add(id);
        else atual.delete(id);
      }
      return atual;
    });
  }

  protected marcarPagina(checked: boolean): void {
    this.marcar(this.visiveis().map(e => e.id), checked);
  }

  protected exportar(): void {
    const selecionados = this.selecionados();
    const registros = this.enderecosFiltrados().filter(e => !selecionados.size || selecionados.has(e.id));
    downloadCsv([
      ['Fornecedor', 'CPF/CNPJ', 'Nome do endereço', 'Tipo', 'Logradouro', 'Número', 'Complemento',
        'Bairro', 'Município', 'UF', 'CEP', 'Principal', 'Status'],
      ...registros.map(e => [e.fornecedores.map(f => f.nome).join(', '),
        e.fornecedores.map(f => this.formatarDocumento(f.documento)).join(', '),
        e.nome, e.tipo, e.logradouro, e.numero, e.complemento ?? '', e.bairro, e.municipio,
        e.uf, this.formatCep(e.cep), e.enderecoPrincipal ? 'Sim' : 'Não', e.ativo ? 'Ativo' : 'Inativo']),
    ], 'enderecos.csv');
  }

  protected abrirFormulario(endereco: CadastroEndereco | null = null): void {
    this.editando.set(endereco);
    this.mensagem.set('');
    this.erroCadastro.set('');
    this.enderecoForm.reset();
    if (endereco) {
      const dados = lerReferencia(endereco);
      this.enderecoForm.patchValue({
        tipoEndereco: dados.tipo,
        nome: endereco.nome,
        cep: this.formatCep(endereco.cep),
        logradouro: endereco.logradouro,
        numero: endereco.numero,
        complemento: endereco.complemento ?? '',
        bairro: endereco.bairro,
        municipio: endereco.municipio,
        uf: endereco.uf,
        pais: endereco.pais,
        referencia: dados.observacoes,
        enderecoPrincipal: dados.enderecoPrincipal,
        recebimentoMercadorias: dados.recebimentoMercadorias,
        entrega: dados.entrega,
        correspondencias: dados.correspondencias,
        ativo: endereco.ativo,
      });
    }
    this.dialog().nativeElement.showModal();
  }

  protected abrirDetalhes(endereco: CadastroEndereco, dialog: HTMLDialogElement): void {
    this.detalhes.set(endereco);
    dialog.showModal();
  }

  protected salvarEndereco(): void {
    if (this.salvando()) return;
    this.erroCadastro.set('');
    const form = this.enderecoForm.getRawValue();
    if (this.enderecoForm.invalid || !form.logradouro.trim() || !form.numero.trim() ||
        !form.bairro.trim() || !form.municipio.trim()) {
      this.enderecoForm.markAllAsTouched();
      this.erroCadastro.set('Confira os campos obrigatórios e informe um CEP de oito dígitos.');
      return;
    }

    const marcadores = usos.filter(uso => form[uso.campo]).map(uso => uso.texto);
    const referencia = [form.tipoEndereco, ...marcadores].join(' | ');
    const payload: Omit<CriarCadastroEnderecoPayload, 'codigoIbgeMunicipio'> = {
      empresaId: this.session.empresaId,
      nome: form.nome.trim() || form.tipoEndereco,
      cep: form.cep,
      logradouro: form.logradouro,
      numero: form.numero,
      complemento: form.complemento || null,
      bairro: form.bairro,
      municipio: form.municipio,
      uf: form.uf,
      pais: form.pais || 'Brasil',
      referencia: [referencia, form.referencia.trim()].filter(Boolean).join('\n'),
      ativo: form.ativo,
    };
    const original = this.editando();
    const id = original?.id;
    const mesmoMunicipio = original?.uf === form.uf &&
      normalizar(original.municipio.trim()) === normalizar(form.municipio.trim());
    const codigoIbge = mesmoMunicipio ? of(original.codigoIbgeMunicipio) : this.api.listarMunicipios().pipe(
      map(municipios => municipios.find(m => m.uf === form.uf &&
        normalizar(m.nome) === normalizar(form.municipio.trim()))?.codigoIbge ?? '0000000'),
    );
    this.salvando.set(true);
    codigoIbge.pipe(
      switchMap(codigoIbgeMunicipio => {
        const dados = { ...payload, codigoIbgeMunicipio };
        return id === undefined ? this.api.criarEndereco(dados) : this.api.atualizarEndereco(id, dados);
      }),
      takeUntilDestroyed(this.destroyRef),
    ).subscribe({
      next: endereco => {
        this.enderecos.update(lista => id === undefined
          ? [endereco, ...lista]
          : lista.map(item => item.id === id ? endereco : item));
        this.pagina.set(Math.min(this.pagina(), this.totalPaginas()));
        this.selecionados.update(selecionados =>
          new Set(this.enderecosFiltrados().filter(item => selecionados.has(item.id)).map(item => item.id)));
        this.mensagem.set(id === undefined ? 'Endereço cadastrado.' : 'Endereço atualizado.');
        this.salvando.set(false);
        this.dialog().nativeElement.close();
      },
      error: error => {
        this.erroCadastro.set(typeof error.error === 'string' ? error.error : 'Não foi possível salvar o endereço.');
        this.salvando.set(false);
      },
    });
  }

  protected formatCep(cep: string): string {
    return cep.replace(/^(\d{5})(\d{3})$/, '$1-$2');
  }

  protected formatarDocumento(documento: string): string {
    const digitos = documento.replace(/\D/g, '');
    if (digitos.length === 14) return digitos.replace(/^(\d{2})(\d{3})(\d{3})(\d{4})(\d{2})$/, '$1.$2.$3/$4-$5');
    if (digitos.length === 11) return digitos.replace(/^(\d{3})(\d{3})(\d{3})(\d{2})$/, '$1.$2.$3-$4');
    return documento;
  }

  protected observacoes(endereco: CadastroEndereco): string {
    return lerReferencia(endereco).observacoes;
  }
}
