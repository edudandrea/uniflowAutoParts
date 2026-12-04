// Local visual check with disposable HTTP fixtures; never transmits to SEFAZ.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const http = require('node:http');
const { spawn } = require('node:child_process');
const { frontendHeaders, fixtureCertificateResponse, loadFiscalCertificate, navigateInApp } = require('./FiscalBrowserFixtures.cjs');
const pause = ms => new Promise(r => setTimeout(r, ms));
const root = path.resolve(__dirname, '../front/dist/uniflow-auto-parts/browser');
const output = process.env.NFE_SCREENSHOT_DIR || os.tmpdir();
const product = { id: 17, sku: 610, descricao: 'FILTRO COMBUSTÍVEL', preco: 83.71, custo: 30, ativo: true, ncm: 84212300, origemMercadoria: '0', unidadeComercial: 'UN' };
const customer = { id: 7, nomeRazaoSocial: 'Mecanica Cecconi Ltda – EPP', cpfCnpj: '88.657.788/0001-54', telefone: '(54) 3214-5566', ativo: true, relacionamento: 1 };
const address = { inscricaoEstadual: '0290123456', indicadorIe: 1, consumidorFinal: false, logradouro: 'Rua das Indústrias', numero: '1450', complemento: 'Sala 02', bairro: 'Distrito Industrial', municipio: 'Caxias do Sul', codigoMunicipio: '4305108', uf: 'RS', cep: '95098340' };
const session = { authenticated: true, available: true, portalUrl: null, empresa: { id: 1, nome: 'AutoParts', razaoSocial: 'AutoParts', cnpj: '12345678000195', hubTenantId: 'visual-1' }, usuario: { id: '1', sujeito: 'visual-1', nome: 'Usuário de teste', email: 'visual@example.test', perfil: 'Operador' } };
let addressRequests = 0, emissions = 0, consultations = 0, confirmations = 0;
let paymentId;
const c6Configurations = new Map();
const invoice = { id: 37, numero: '2', serie: '1', chaveAcesso: '43'+'1'.repeat(42), ambiente: 1, situacao: 'Processando', codigo: '', motivo: 'Aguardando validação da SEFAZ', protocolo: '', podeReenviar: false };
const certificate = { fileName: 'fixture.pfx', base64: 'browser-fixture-only', password: 'fixture-only', uf: 'RS', environment: 'producao' };
const fixtures = { '/api/auth/session': session, '/api/fiscal/ambiente': { environment: 'producao', seriePadrao: 1 }, '/api/clientes': [customer], '/api/produtos': { produtos: [product], total: 1 }, '/api/fiscal/destinatario/7': address, '/api/formas-pagamento': [{ tipo: 'pix', ativa: true }, { tipo: 'boleto', ativa: true }, { tipo: 'debito', ativa: false }] };
const server = http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (url.pathname.startsWith('/api/')) {
    if (fixtureCertificateResponse(req, res, url.pathname)) return;
    const c6Product = /^\/api\/formas-pagamento\/c6\/(cartoes|boleto)$/.exec(url.pathname)?.[1];
    if (c6Product && req.method === 'GET') {
      const config = c6Configurations.get(c6Product) ?? { ambiente: 'homologacao', clientId: '', configurada: false };
      res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(config));
      return;
    }
    if (c6Product && req.method === 'PUT') {
      let body = '';
      req.on('data', chunk => { body += chunk; });
      req.on('end', () => {
        for (const value of ['producao', 'app-c6-fixture', 'secret-c6-fixture', 'cert.crt', 'cert.key']) {
          assert.ok(body.includes(value), `Formulário C6 não enviou ${value}`);
        }
        const config = { ambiente: 'producao', clientId: 'app-c6-fixture', configurada: true };
        c6Configurations.set(c6Product, config);
        res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(config));
      });
      return;
    }
    if (req.method === 'PUT' && url.pathname === '/api/formas-pagamento/pix') {
      let body = '';
      req.on('data', chunk => { body += chunk; });
      req.on('end', () => {
        const method = JSON.parse(body);
        assert.equal(method.chavePix, 'loja@example.test');
        assert.equal(method.nomeRecebedor, 'Loja de Peças');
        assert.equal(method.cidadeRecebedor, 'São Paulo');
        res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(method));
      });
      return;
    }
    if (url.pathname === '/api/formas-pagamento/pix/qrcode') {
      paymentId = url.searchParams.get('pagamentoId');
      assert.equal(url.searchParams.get('valor'), '83.71');
      res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({ payload: 'codigo-pix-teste', pngBase64: 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMB/6aX2bkAAAAASUVORK5CYII=', codigo: 'preview-fixture' })); return;
    }
    if (req.method === 'POST' && url.pathname === '/api/formas-pagamento/pix/confirmacoes') {
      let body = '';
      req.on('data', chunk => { body += chunk; });
      req.on('end', () => {
        const confirmation = JSON.parse(body);
        assert.equal(confirmation.pagamentoId, paymentId);
        assert.equal(confirmation.clienteId, customer.id);
        assert.equal(confirmation.valor, 83.71);
        assert.equal(confirmation.codigoQr, 'preview-fixture');
        confirmations++;
        res.writeHead(204).end();
      });
      return;
    }
    if (req.method === 'POST' && url.pathname === '/api/notas-fiscais/emitir') {
      assert.equal(confirmations, 1);
      emissions++; res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(invoice)); return;
    }
    if (req.method === 'POST' && url.pathname === '/api/notas-fiscais/37/consultar') {
      consultations++; res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({ codigo: '105', motivo: 'Lote em processamento', situacao: 'Processando', pendente: false })); return;
    }
    if (url.pathname === '/api/notas-fiscais') {
      res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify({ notas: [{ ...invoice, cliente: customer.nomeRazaoSocial, documentoCliente: customer.cpfCnpj, emissao: '2026-11-13T19:00:00Z', tipo: 'NFe', valor: 83.71, temPdf: false, podeCancelar: false, podeCorrigir: false }], total: 1, pagina: 1, tamanhoPagina: 10, resumo: { emitidas: 1, autorizadas: 0, processando: 1, canceladas: 0, valorTotal: 0 } })); return;
    }
    if (req.method !== 'GET' || !fixtures[url.pathname]) { res.writeHead(404).end(); return; }
    if (url.pathname.includes('/destinatario/')) addressRequests++;
    res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(fixtures[url.pathname])); return;
  }
  let file = path.resolve(root, '.' + decodeURIComponent(url.pathname));
  if (!file.startsWith(root + path.sep)) file = path.join(root, 'index.html');
  if (!fs.existsSync(file) || !fs.statSync(file).isFile()) file = path.join(root, 'index.html');
  const type = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.ico': 'image/x-icon' }[path.extname(file)] || 'application/octet-stream';
  res.writeHead(200, frontendHeaders(type)); fs.createReadStream(file).pipe(res);
});
(async () => {
  await new Promise(r => server.listen(0, '127.0.0.1', r));
  const origin = `http://127.0.0.1:${server.address().port}`;
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'autoparts-nfe-review-'));
  const edge = spawn('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', ['--headless', '--disable-gpu', '--no-first-run', '--disable-extensions', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { windowsHide: true, stdio: 'inherit' });
  let socket;
  const errors = [];
  try {
    let targets;
    for (let i = 0; i < 60; i++) {
      try {
        const [browserPort] = fs.readFileSync(path.join(profile, 'DevToolsActivePort'), 'utf8').split(/\r?\n/);
        targets = await (await fetch(`http://127.0.0.1:${browserPort}/json`)).json();
        if (targets.some(t => t.type === 'page')) break;
      } catch { /* Edge is still starting. */ }
      await pause(200);
    }
    assert.ok(targets, 'Browser failed to start');
    socket = new WebSocket(targets.find(t => t.type === 'page').webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
      socket.addEventListener('open', resolve, { once: true });
      socket.addEventListener('error', event => reject(new Error(event.message || 'Falha ao conectar ao Edge')), { once: true });
    });
    let sequence = 0; const pending = new Map();
    const send = (method, params = {}) => new Promise((resolve, reject) => { const id = ++sequence; pending.set(id, { resolve, reject }); socket.send(JSON.stringify({ id, method, params })); });
    socket.onmessage = e => { const m = JSON.parse(e.data); if (m.id) { const p = pending.get(m.id); pending.delete(m.id); m.error ? p.reject(m.error) : p.resolve(m.result); } else if (m.method === 'Runtime.exceptionThrown') errors.push(m.params.exceptionDetails); };
    const evaluate = async expression => { const v = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }); if (v.exceptionDetails) throw Error(JSON.stringify(v.exceptionDetails)); return v.result.value; };
    const waitFor = async expression => { for (let i = 0; i < 100; i++) { if (await evaluate(expression)) return; await pause(100); } throw Error('Timeout: ' + expression); };
    await send('Page.enable'); await send('Runtime.enable');
    await send('Emulation.setDeviceMetricsOverride', { width: 1360, height: 1000, deviceScaleFactor: 1, mobile: false });
    const draft = { cliente: customer, itens: [{ produto: product, quantidade: 1, preco: 83.71, desconto: 0 }], pagamentos: [{ id: 1, forma: 'Pix', valor: 83.71 }], tipo: 'Venda', vendedor: '', emitir: true, modelo: '55', finalidade: 'Normal', natureza: 'Venda de mercadoria adquirida ou recebida de terceiros', cfop: '5102', serie: '1', desconto: 0, frete: 0, despesas: 0, observacoes: '', csosn: '102' };
    await send('Page.addScriptToEvaluateOnNewDocument', { source: `if (location.origin === ${JSON.stringify(origin)}) localStorage.setItem('uniflow:certificado:empresa-1:usuario-visual-1', ${JSON.stringify(JSON.stringify(certificate))}); if (location.origin === ${JSON.stringify(origin)}) localStorage.setItem('uniflow:venda:rascunho:empresa-1:usuario-visual-1', ${JSON.stringify(JSON.stringify(draft))});` });
    await loadFiscalCertificate(send, evaluate, waitFor, origin, '/app/vendas');
    await waitFor("!!document.querySelector('.finish-button') && !document.querySelector('.sales-page > .notice.error')");
    await waitFor("!!document.querySelector('.pix-details img')");
    assert.deepEqual(await evaluate("Array.from(document.querySelectorAll('.payment-row select option')).map(o => o.value)"), ['', 'Pix', 'Boleto']);
    await evaluate("document.querySelector('.finish-button').click(); true");
    await waitFor("document.querySelector('.swal2-html-container')?.textContent.includes('Confirme cada recebimento Pix')");
    assert.equal(emissions, 0);
    await evaluate("document.querySelector('.swal2-confirm').click(); true");
    await waitFor("!document.querySelector('.swal2-container')");
    await evaluate("document.querySelector('.pix-actions button:last-child').click(); true");
    await waitFor("document.querySelector('.swal2-title')?.textContent.includes('Confirmar recebimento Pix')");
    await evaluate("document.querySelector('.swal2-confirm').click(); true");
    await waitFor("!!document.querySelector('.pix-confirmed') && !document.querySelector('.swal2-container')");
    assert.equal(confirmations, 1);
    await evaluate("document.querySelector('.finish-button').click(); true");
    await waitFor("document.querySelector('.sale-review').open && document.querySelector('[aria-label=\"Logradouro do destinatário\"]')?.value === 'Rua das Indústrias'");
    assert.equal(addressRequests, 1, 'Address must load automatically');
    assert.equal(await evaluate("document.querySelector('[aria-label=\"Código IBGE do destinatário\"]').value"), '4305108');
    assert.equal(await evaluate("document.querySelector('.review-navigation').children.length"), 4);
    const desktop = await send('Page.captureScreenshot', { format: 'png' }); fs.writeFileSync(path.join(output, 'nfe-review-desktop.png'), Buffer.from(desktop.data, 'base64'));
    await evaluate("document.querySelectorAll('.review-navigation button')[2].click(); true");
    assert.equal(await evaluate("document.querySelectorAll('.review-navigation button')[2].getAttribute('aria-current')"), 'location');
    await send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 1, mobile: true }); await pause(200);
    assert.equal(await evaluate("document.querySelector('.sale-review').scrollWidth <= document.querySelector('.sale-review').clientWidth + 1"), true, 'Dialog overflow on mobile');
    assert.equal(await evaluate("document.querySelector('.invoice-button').getBoundingClientRect().bottom <= innerHeight"), true, 'Emission button outside viewport');
    await evaluate("document.querySelector('.review-body').scrollTop = 0; true");
    const mobile = await send('Page.captureScreenshot', { format: 'png' }); fs.writeFileSync(path.join(output, 'nfe-review-mobile.png'), Buffer.from(mobile.data, 'base64'));
    await evaluate("document.querySelector('.invoice-button').click(); true");
    await waitFor("!!document.querySelector('.swal2-icon.swal2-info') && !!document.querySelector('dialog[open] .swal2-container')");
    assert.equal(emissions, 1);
    assert.ok(await evaluate("document.querySelector('.swal2-html-container').textContent.includes('Aguardando validação')"));
    assert.ok(await evaluate("(() => { const e=document.querySelector('.swal2-confirm'),r=e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)); })()"), 'Alert confirm must be clickable inside the native dialog');
    await waitFor("getComputedStyle(document.querySelector('.swal2-popup')).opacity === '1'");
    await pause(350);
    const pendingAlert=await send('Page.captureScreenshot',{ format:'png' }); fs.writeFileSync(path.join(output,'sale-pending-alert-mobile.png'),Buffer.from(pendingAlert.data,'base64'));
    await evaluate("document.querySelector('.swal2-confirm').click(); true");
    await waitFor("!document.querySelector('.swal2-container')");
    await evaluate("document.querySelector('.new-sale-button').click(); true");
    await waitFor("!!document.querySelector('.swal2-cancel')");
    await evaluate("document.querySelector('.swal2-cancel').click(); true");
    await waitFor("!document.querySelector('.swal2-container')");
    assert.ok(await evaluate("!!document.querySelector('.emission-result')"));
    await evaluate("document.querySelector('.new-sale-button').click(); true");
    await waitFor("!!document.querySelector('.swal2-cancel')");
    await evaluate("document.querySelector('.swal2-confirm').click(); true");
    await waitFor("!document.querySelector('.sale-review').open && !!document.querySelector('.swal2-success')");
    assert.equal(await evaluate("document.querySelector('.sale-fields').disabled"), false);
    assert.equal(await evaluate("localStorage.getItem('uniflow:venda:rascunho:empresa-1:usuario-visual-1')"), null);
    assert.equal(emissions, 1, 'Starting another sale must never retransmit the prior invoice');
    await evaluate("document.querySelector('.swal2-confirm').click(); true");
    await navigateInApp(evaluate, '/app/notas');
    await waitFor("document.querySelector('tbody')?.textContent.includes('Em processamento')");
    await evaluate("document.querySelector('.row-actions .action').click(); true");
    await waitFor("!!document.querySelector('.swal2-info')");
    assert.equal(consultations, 1);
    assert.ok(await evaluate("document.querySelector('.swal2-html-container').textContent.includes('Lote em processamento')"));
    await send('Page.navigate', { url: origin + '/app/configuracoes/formas-pagamento' });
    await waitFor("!!document.querySelector('button[aria-label=\"Editar Pix\"]')");
    await evaluate("document.querySelector('button[aria-label=\"Editar Pix\"]').click(); true");
    await evaluate(`(() => {
      for (const [name, value] of Object.entries({ chavePix: 'loja@example.test', nomeRecebedor: 'Loja de Peças', cidadeRecebedor: 'São Paulo' })) {
        const input = document.querySelector('input[name="' + name + '"]');
        input.value = value;
        input.dispatchEvent(new Event('input', { bubbles: true }));
      }
      document.querySelector('form button[type="submit"]').click();
      return true;
    })()`);
    await waitFor("document.querySelector('.payment-settings .success')?.textContent.includes('salva')");
    const openC6 = async label => {
      await evaluate(`document.querySelector('button[aria-label="' + ${JSON.stringify(label)} + '"]').click(); true`);
      await evaluate("Array.from(document.querySelectorAll('button')).find(b => b.textContent.trim() === 'Configurar integração').click(); true");
      await waitFor("!!document.querySelector('#payment-c6-client-id')");
    };
    await openC6('Editar Cartão de débito');
    await evaluate(`(() => {
      const environment = document.querySelector('#payment-c6-environment');
      environment.value = 'producao';
      environment.dispatchEvent(new Event('change', { bubbles: true }));
      const clientId = document.querySelector('#payment-c6-client-id');
      clientId.value = 'app-c6-fixture';
      clientId.dispatchEvent(new Event('input', { bubbles: true }));
      document.querySelector('#payment-c6-secret').value = 'secret-c6-fixture';
      for (const [id, filename] of [['payment-c6-certificate', 'cert.crt'], ['payment-c6-key', 'cert.key']]) {
        const files = new DataTransfer();
        files.items.add(new File(['browser-fixture-only'], filename));
        document.getElementById(id).files = files.files;
      }
      return true;
    })()`);
    await evaluate("document.querySelector('.payment-settings form button[type=submit]').click(); true");
    await waitFor("document.querySelector('.payment-settings .success')?.textContent.includes('Configuração do C6 salva')");
    assert.equal(await evaluate("document.querySelector('#payment-c6-secret').value"), '');
    await openC6('Cadastrar Cartão de crédito');
    assert.equal(await evaluate("document.querySelector('#payment-c6-client-id').value"), 'app-c6-fixture');
    assert.equal(await evaluate("document.querySelector('#payment-c6-environment').value"), 'producao');
    await openC6('Editar Boleto');
    assert.equal(await evaluate("document.querySelector('#payment-c6-client-id').value"), '');
    assert.equal(await evaluate("document.querySelector('#payment-c6-secret').required"), true);
    assert.deepEqual(errors, [], 'Browser runtime errors');
    console.log('Sales browser checks passed: C6 and Pix settings, Pix QR Code, confirmation before NF-e, pending sale recovery and desktop/mobile review. Mock API only.');
  } finally { socket?.close(); edge.kill(); server.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; server.close(); });
