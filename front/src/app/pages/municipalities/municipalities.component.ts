import { Component, computed, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { Municipio } from '../../core/app-models';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

const porPagina = 10;
const quantidadeNumeros = 5;
const ordemMunicipios = new Intl.Collator('pt-BR', { sensitivity: 'base' });

@Component({
  selector: 'app-municipalities',
  imports: [AppIconComponent, ReactiveFormsModule],
  templateUrl: './municipalities.component.html',
  styleUrl: './municipalities.component.scss',
})
export class MunicipalitiesComponent {
  private readonly api = inject(ApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('municipioDialog');
  private readonly municipios = signal<Municipio[]>([]);
  protected readonly busca = signal('');
  protected readonly uf = signal('');
  protected readonly origem = signal('');
  protected readonly crescente = signal(true);
  protected readonly pagina = signal(1);
  protected readonly carregando = signal(false);
  protected readonly erro = signal('');
  protected readonly salvando = signal(false);
  protected readonly erroCadastro = signal('');
  protected readonly mensagem = signal('');
  protected readonly erroAcao = signal('');
  protected readonly detalhes = signal<Municipio | null>(null);
  protected readonly ultimaConsulta = signal<Date | null>(null);
  protected readonly numero = new Intl.NumberFormat('pt-BR');
  protected readonly hora = new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit' });
  protected readonly data = new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short' });
  protected readonly form = inject(FormBuilder).nonNullable.group({
    nome: ['', [Validators.required, Validators.maxLength(120)]],
    uf: ['', Validators.required],
    codigoIbge: ['', [Validators.required, Validators.pattern(/^[0-9]{7}$/)]],
  });

  protected readonly total = computed(() => this.municipios().length);
  protected readonly ufs = computed(() => [...new Set(this.municipios().map(m => m.uf))].sort());
  protected readonly filtrados = computed(() => {
    const busca = this.normalizar(this.busca().trim());
    const uf = this.uf();
    const origem = this.origem();
    const resultado = this.municipios().filter(m =>
      (!uf || m.uf === uf) &&
      (!origem || m.origem === origem) &&
      (!busca || m.codigoIbge.includes(busca) || this.normalizar(m.nome).includes(busca)),
    );
    const direcao = this.crescente() ? 1 : -1;
    return resultado.sort((a, b) => direcao * ordemMunicipios.compare(a.nome, b.nome) ||
      ordemMunicipios.compare(a.uf, b.uf) || a.codigoIbge.localeCompare(b.codigoIbge));
  });
  protected readonly totalPaginas = computed(() => Math.max(1, Math.ceil(this.filtrados().length / porPagina)));
  protected readonly inicio = computed(() => (this.pagina() - 1) * porPagina);
  protected readonly visiveis = computed(() => this.filtrados().slice(this.inicio(), this.inicio() + porPagina));
  protected readonly paginas = computed(() => {
    const total = this.totalPaginas();
    const inicio = Math.max(1, Math.min(this.pagina() - 2, total - quantidadeNumeros + 1));
    const janela = Array.from({ length: Math.min(total, quantidadeNumeros) }, (_, i) => inicio + i);
    const numeros = [...new Set([1, ...janela, total])];
    return numeros.flatMap<number | string>((pagina, i) => {
      const anterior = numeros[i - 1] ?? 0;
      const intervalo = pagina - anterior;
      if (intervalo === 2) return [anterior + 1, pagina];
      if (intervalo > 2) return [`intervalo-${anterior}`, pagina];
      return [pagina];
    });
  });

  constructor() {
    this.carregar();
  }

  protected carregar(): void {
    this.carregando.set(true);
    this.erro.set('');
    this.api.listarMunicipios().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: municipios => {
        this.municipios.set(municipios);
        this.ultimaConsulta.set(new Date());
        this.pagina.set(Math.min(this.pagina(), this.totalPaginas()));
        this.carregando.set(false);
      },
      error: () => {
        this.erro.set('Não foi possível carregar os municípios.');
        this.carregando.set(false);
      },
    });
  }

  protected limparFiltros(): void {
    this.busca.set('');
    this.uf.set('');
    this.origem.set('');
    this.pagina.set(1);
  }

  protected alternarOrdem(): void {
    this.crescente.update(crescente => !crescente);
    this.pagina.set(1);
  }

  protected abrir(): void {
    this.form.reset();
    this.erroCadastro.set('');
    this.mensagem.set('');
    this.erroAcao.set('');
    this.dialog().nativeElement.showModal();
  }

  protected consultar(municipio: Municipio, dialog: HTMLDialogElement): void {
    this.detalhes.set(municipio);
    dialog.showModal();
  }

  protected async copiarCodigo(codigoIbge: string): Promise<void> {
    this.mensagem.set('');
    this.erroAcao.set('');
    try {
      await navigator.clipboard.writeText(codigoIbge);
      this.mensagem.set(`Código IBGE ${codigoIbge} copiado.`);
    } catch {
      this.erroAcao.set('Não foi possível copiar o código IBGE.');
    }
  }

  protected salvar(): void {
    if (this.salvando()) return;
    this.erroCadastro.set('');
    const dados = this.form.getRawValue();
    if (this.form.invalid || !dados.nome.trim()) {
      this.erroCadastro.set('Informe o nome, a UF e um código IBGE de sete dígitos.');
      return;
    }
    this.salvando.set(true);
    this.api.criarMunicipio(dados).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: municipio => {
        this.salvando.set(false);
        this.dialog().nativeElement.close();
        this.mensagem.set(`${municipio.nome} (${municipio.uf}) foi cadastrado.`);
        this.municipios.update(municipios => [...municipios, { ...municipio, origem: 'manual' }]);
        this.limparFiltros();
        this.busca.set(municipio.codigoIbge);
      },
      error: erro => {
        this.salvando.set(false);
        this.erroCadastro.set(typeof erro.error === 'string' ? erro.error : 'Não foi possível cadastrar o município.');
      },
    });
  }

  private normalizar(texto: string): string {
    return texto.normalize('NFD').replace(/\p{M}/gu, '').toLocaleLowerCase('pt-BR');
  }
}
