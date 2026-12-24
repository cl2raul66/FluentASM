### Especificación Técnica y Funcional del Registro gpr1 (RCX) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador moderno requiere establecer una separación tajante entre la sintaxis expuesta al usuario (Frontend) y los mecanismos físicos y de codificación dictados por la arquitectura del procesador (Backend). Dentro de la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general identificado en la sintaxis propuesta como  **gpr1**  cumple el rol del registro contador histórico ( *Count Register* , tradicionalmente denominado RCX, ECX, CX, CL o CH).  
Este documento ofrece la especificación técnica completa de gpr1, detallando cómo se estructuran sus accesos en el código fuente y de qué manera el compilador debe traducir y gestionar sus comportamientos implícitos en la arquitectura de silicio.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje reemplaza las nomenclaturas heterogéneas heredadas de la era de 16/32 bits por un esquema de indexación numérica homogéneo (gpr0 a gpr15) combinado con un modificador explícito de rango de bits.

##### 1.1 Identificador Principal y Subregistros

En la sintaxis propuesta, el registro  **gpr1**  ofrece cinco formas explícitas de acceso según el ancho del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr1  (o gpr1:64),64 bits,RCX,Acceso al registro completo de 64 bits (bits 63..0).  
gpr1:32,32 bits,ECX,Porción de 32 bits inferiores (bits 31..0).  
gpr1:16,16 bits,CX,Porción de 16 bits inferiores (bits 15..0).  
gpr1:8,8 bits,CL,Byte inferior (bits 7..0).  
gpr1:8..15,8 bits,CH,Byte alto heredado (bits 15..8).

##### 1.2 Principios de Homogeneidad en el Frontend

1. **Ortogonalidad de Nombres** : El programador interactúa con gpr1 utilizando exactamente las mismas reglas de indexación que con cualquier otro registro (gpr0 o gpr15), eliminando la necesidad de memorizar prefijos históricos como E o R.  
2. **Acceso Explícito a Subcampos** : La notación gpr1:rango visibiliza inmediatamente en el código fuente la precisión de la operación (8, 16, 32 o 64 bits), facilitando el análisis estático de tipos y la detección de desbordamientos.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

La capa del ensamblador y del generador de código debe mapear las instrucciones escritas en la sintaxis gpr1 a los formatos binarios y reglas operativas del microprocesador x64.

##### 2.1 Codificación Binaria Interna

En el código máquina de x64, dentro de los campos reg o r/m del byte ModR/M (y en la estructura SIB), el registro gpr1 se codifica mediante el patrón de 3 bits  **001**  (índice 1).

##### 2.2 Reglas de Modificación de Bits en Silicio

Al ejecutar operaciones de escritura sobre las distintas porciones de gpr1, la unidad aritmético-lógica (ALU) y el archivo de registros físicos aplican las siguientes reglas:

* **Escrituras en**  **gpr1:32**  **(32 bits)** : Al escribir en la porción de 32 bits, el hardware aplica  **extensión a cero automática**  sobre los 32 bits superiores del registro (bits 63..32). El contenido previo de la mitad superior se descarta por completo.  
* **Escrituras en**  **gpr1:16**  **y**  **gpr1:8**  **(16 y 8 bits)** : Las escrituras en las porciones de 16 u 8 bits inferiores  **preservan intactos**  los bits superiores no modificados (los 48 o 56 bits superiores, respectivamente).  
* **Restricción de Prefijo REX sobre**  **gpr1:8..15** : El byte alto CH (gpr1:8..15) solo puede direccionarse en instrucciones que  **no contengan un prefijo REX** . Si una instrucción utiliza un prefijo REX (requerido para acceder a 64 bits, a registros gpr8–gpr15, o a bytes bajos uniformes como SIL/DIL), el hardware reinterpreta la codificación 4–7 como los bytes bajos SPL, BPL, SIL, DIL. El ensamblador debe marcar como error sintáctico cualquier intento de combinar gpr1:8..15 con operandos de 64 bits o registros extendidos.

#### 3\. Backend: Usos Implícitos del Hardware x64

Aun cuando en la sintaxis del lenguaje gpr1 se expresa de forma ortogonal, existen múltiples instrucciones en la arquitectura x64 que exigen de forma obligatoria e implícita el uso de este registro. El compilador debe reservar o gestionar gpr1 al emitir dichas instrucciones:

##### 3.1 Conteo en Operaciones de Desplazamiento y Rotación

Para todas las instrucciones de desplazamiento (SHL, SHR, SAR) y rotación (ROL, ROR, RCL, RCR) donde la cantidad de bits a desplazar no se especifica mediante una constante inmediata, la arquitectura exige utilizar el subregistro de byte bajo  **gpr1:8**  **(**  **CL**  **)** :

* En operandos de 64 bits, el procesador enmascara el valor de gpr1:8 a los 6 bits menos significativos (rango de 0 a 63 desplazamientos).  
* En operandos de 32, 16 u 8 bits, el valor se enmascara a los 5 bits menos significativos (rango de 0 a 31).

##### 3.2 Iteración de Bucles y Saltos Condicionales por Conteo

* **Instrucciones**  **LOOP**  **,**  **LOOPE**  **,**  **LOOPNE** : Decrementan implícitamente en 1 el contenido de gpr1 (RCX o ECX) sin alterar las banderas de estado (RFLAGS) y realizan un salto relativo si gpr1 es diferente de cero (y se cumple la condición de bandera correspondiente).  
* **Instrucción**  **JRCXZ**  **/**  **JECXZ** : Evalúa el valor de gpr1 (RCX o ECX) y efectúa un salto condicional si el registro contiene exactamente cero, previniendo la entrada a bucles con contador nulo.

##### 3.3 Operaciones de Cadenas y Memoria Repetidas

En las instrucciones de manipulación de bloques de memoria (MOVS, STOS, CMPS, LODS, SCAS) combinadas con prefijos de repetición (REP, REPE, REPNE), el registro  **gpr1**  actúa como el contador de iteraciones. Con cada elemento procesado, el hardware decrementa automáticamente gpr1 hasta alcanzar cero.

##### 3.4 Instrucciones de Control de Sistema y Virtualización

* **Llamadas al Sistema (**  **SYSCALL**  **/**  **SYSRET**  **)** : En el modo de 64 bits, la instrucción de llamada al sistema SYSCALL almacena implícitamente la dirección de retorno (el valor del RIP actual) dentro del registro gpr1 (RCX) antes de transferir el control al kernel.  
* **Consulta de Capacidades del Procesador (**  **CPUID**  **)** : Para subfunciones o hojas secundarias ( *sub-leaves* ), gpr1:32 (ECX) se utiliza como parámetro de entrada para seleccionar el subíndice de consulta, y retorna máscaras de características de hardware soportadas (como extensiones AVX, FMA o SSE4.2).  
* **Instrucciones de Virtualización (VMX / SVM)** : Operaciones como VMCALL o instrucciones de gestión del hipervisor utilizan gpr1 para la transferencia de punteros de estructuras de control de máquina virtual.

#### 4\. Backend: Rol en Convenciones de Llamadas (ABI)

El generador de código debe considerar el rol de gpr1 en las convenciones de interfaz de binarios de aplicación (ABI) según el sistema operativo de destino:

* **Microsoft x64 Calling Convention (Windows)** : gpr1 (RCX) es el registro asignado para pasar el  **primer argumento**  de entero o puntero a una función.  
* **System V AMD64 ABI (Linux, macOS, BSD)** : gpr1 (RCX) se utiliza para pasar el  **cuarto argumento**  de entero o puntero a una función (después de RDI, RSI y RDX).

#### 5\. Resumen de Implementación para el Diseñador del Compilador

Componente,Capa de Análisis,Responsabilidad del Sistema  
Sintaxis Explícita,Frontend,"Validar la notación gpr1 y los rangos :64, :32, :16, :8, :8..15."  
Asignación de Registros,Backend (IR/CG),"Incluir gpr1 en el conjunto general de 16 registros, con prioridad de reserva cuando se emitan desplazamientos dinámicos o bucles."  
Verificación REX,Backend (Assembler),Rechazar combinaciones de gpr1:8..15 con prefijos REX en la emisión binaria.  
Emisión Binaria,Backend (Codificador),Mapear gpr1 al valor binario 001 en los bytes ModR/M o SIB.  
