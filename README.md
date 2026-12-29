# Edição de diagnóstico limitado

Somente bancada isolada. Esta variante substitui a coleta contínua e a reconexão por três testes manuais. O padrão verifica exclusivamente a identidade CIP. O segundo faz uma leitura após verificar a identidade. O terceiro permite até cinco leituras na mesma conexão com pausa mínima de três segundos. A primeira falha encerra a tentativa. O simulador continua local. Cards após conclusão são capturas estáticas. O envio TX indica conclusão da escrita no socket local, sem garantir recebimento pelo mestre.

Compare o funcionamento da interface web e dos indicadores do mestre antes e depois de cada teste. Pare se a comunicação se degradar. Registre IP, firmware e parâmetros Fieldbus sem modificá-los. Uma resposta incompleta diferencia espera do cabeçalho de espera do corpo. Nenhum timeout isolado demonstra travamento do mestre.

# CodeControl IO-Link Explorer

Aplicativo experimental de bancada para IFM AL1123. WPF em .NET 10 com núcleo C# independente do Studio. Somente leitura. Não requer serviço, instalação do Studio, servidor ou banco.

## Executar

1. Abra [Actions](https://github.com/Ilgnerbecheleni/codecontrol-iolink-explorer/actions/workflows/windows.yml), selecione uma execução bem-sucedida e baixe CodeControl-IO-Link-Explorer-win-x64. Extraia o ZIP inteiro e abra CodeControl.IOLink.Desktop.exe.
2. Clique em **Simular**. Selecione X01. O card X01 simula um TN2511 entre 22,5 e 26,4 °C. Compare com o painel manual usando byte 0, bit 2, 14 bits com sinal, Big-endian, fator 0,1 e ajuste 0. X04 apresenta dado inválido e X05–X08 estão sem sensor. São dados fictícios.
3. Pare a simulação. Em bancada isolada, use o IP real do AL1123. O endereço preenchido é um exemplo. A porta do mestre deve estar previamente configurada para IO-Link, com um sensor conhecido. Confira a versão do firmware e a referência do sensor.
4. Comece pelo Assembly 100, TCP 44818, intervalo de 3000 ms. Selecione uma leitura e clique em **Executar teste**. Confira o nome do mestre, o PQI, VID e DID e compare o hexadecimal com o software de referência. Varie a grandeza em bancada e compare dois pontos. Teste também a desconexão do sensor.
5. Se houver recusa CIP, salve o log antes de experimentar 101 ou 102, que não contêm VID/DID. Os formatos não são intercambiáveis. Não altere a configuração do mestre para forçar resposta. A aceitação de leitura explícita e a atualização dos dados sem scanner devem ser testadas no firmware real.

## Interpretação

O botão Conectar faz RegisterSession e SendRRData com Get_Attribute_Single. Identidade 1/1/7, 1/1/1 e 1/1/3 e Assembly 4/100,101 ou 102/3 (decimal). O nome é informativo. A identificação exige Vendor ID CIP 322 e Product Code 1123 (manual, pág. 85). Não abre conexão cíclica de propriedade, não envia comandos de saída ou de parametrização. Falhas removem as leituras. Não há reconexão automática. Timeout por operação ajustável entre 4 e 15 segundos. Parar ou fechar tenta UnRegisterSession antes de liberar o socket. Erros de identidade ou de resposta CIP exigem revisão manual. O intervalo informado é uma pausa após a resposta, não o RPI.

| Instância | Início PQI | Passo PQI | Início dos dados | Identificação |
|---|---:|---:|---:|---|
|100|46|18|190|VID e DID|
|101|46|2|62|—|
|102|4|2|20|—|

Largura inferida pelo tamanho total, 2, 4, 8, 16 ou 32 bytes por porta incluindo preenchimento. É a área reservada, não necessariamente o tamanho útil do sensor. Byte inicial contado a partir de zero dentro da porta. Bit 0 é o menos significativo depois de ordenar os bytes do campo. Inteiros de 1 a 32 bits. Resultado = inteiro × fator + ajuste. A escala, a ordem e a unidade precisam ser confirmadas no manual do sensor. Cada card abre a interpretação manual da sua porta, preservada em memória durante a sessão. Nos cards, apenas o perfil IFM TN2511 (310/582, Assembly 100) converte automaticamente em °C. Para TN2511 com PQI 05 00, o card exibe o valor em laranja apenas para diagnóstico. Pode estar congelado. A qualidade permanece inválida e a conversão manual fica suspensa. X04 simula esse caso com 06 18 (39,0 °C). Demais sensores mostram prévia hexadecimal, com todos os bytes no detalhe. A conversão manual é independente do perfil automático. Sem importação IODD nesta etapa.

Consulte o [manual AL1123](https://www.instrumart.com/assets/ifm-efector-io-link-master-standardline-manual-AL1123.pdf), páginas 61–66 e 88. A leitura explícita não garante que os valores estejam sendo renovados pelo mestre. Não use para controle ou proteção. O log contém dados de equipamento e os 300 últimos registros. Revise antes de compartilhar.

## Desenvolvimento

No Windows com SDK .NET 10, execute na raiz

~~~powershell
dotnet build -c Release
dotnet run --project Tests -c Release
dotnet run --project Desktop -c Release
dotnet publish Desktop -c Release -r win-x64 --self-contained true -o publish
~~~

Os testes usam um servidor TCP temporário em loopback. Não acessam uma rede industrial. O fluxo Windows valida também a abertura do executável e a seleção automática de X01 na simulação.
