### Especificación Técnica y Funcional del Registro gpr2 (RDX) en Arquitectura x64

El diseño de un lenguaje de programación y ensamblador moderno exige mantener una separación clara entre la interfaz sintáctica expuesta al desarrollador ( **Frontend** ) y las reglas físicas de codificación y silicio dictadas por la arquitectura de la CPU ( **Backend** ). En la arquitectura de 64 bits (AMD64 / Intel 64), el registro de propósito general identificado sintácticamente como  **gpr2**  cumple la función del registro de datos histórico ( *Data Register* , denominado tradicionalmente RDX, EDX, DX, DL o DH).  
Este documento establece la especificación técnica completa del registro gpr2, detallando el modelo de subregistros en la sintaxis propuesta y las operaciones implícitas que el compilador debe gestionar a nivel de código máquina.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje abstrae la nomenclatura heredada de 16 y 32 bits mediante un esquema homogéneo de índices numéricos (gpr0 a gpr15) combinado con un modificador explícito del ancho de bits (gprX:rango).

##### 1.1 Identificador Principal y Subregistros

En el código fuente, el registro  **gpr2**  proporciona cinco formas explícitas de acceso según la precisión requerida por el operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr2  (o gpr2:64),64 bits,RDX,Acceso al registro completo de 64 bits (bits 63..0).  
gpr2:32,32 bits,EDX,Porción de 32 bits inferiores (bits 31..0).  
gpr2:16,16 bits,DX,Porción de 16 bits inferiores (bits 15..0).  
gpr2:8,8 bits,DL,Byte inferior (bits 7..0).  
gpr2:8..15,8 bits,DH,Byte alto heredado (bits 15..8).

##### 1.2 Principios de Homogeneidad en el Frontend

1. **Ortogonalidad Sintáctica** : La notación gpr2 se rige exactamente por las mismas reglas de indexación que los demás registros del sistema, eliminando acrónimos históricos como E o R.  
2. **Claridad de Tipado y Ancho** : El especificador :ancho visibiliza la precisión exacta de la instrucción directamente en el código fuente, simplificando el análisis estático y la legibilidad.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

El generador de código y el ensamblador deben traducir las operaciones sobre gpr2 a las estructuras binarias y comportamientos físicos del procesador.

##### 2.1 Codificación Binaria Interna

En la codificación de instrucciones x64, dentro de los campos reg o r/m del byte ModR/M y en la estructura de direccionamiento SIB, gpr2 está representado por el patrón de 3 bits  **010**  **(índice 2\)** .

##### 2.2 Reglas de Modificación de Bits en Silicio

Al ejecutar operaciones de escritura sobre las porciones de gpr2, el archivo de registros físicos aplica las siguientes reglas de arquitectura:

* **Operación sobre**  **gpr2:32** : La ALU  **aplica extensión a cero automática**  sobre los 32 bits superiores (bits 63..32) del registro completo.  
* **Operación sobre**  **gpr2:16**  **,**  **gpr2:8**  **y**  **gpr2:8..15** : La ALU  **preserva intactos**  los bits superiores no modificados (48 bits para 16 bits; 56 bits para 8 bits).  
* **Incompatibilidad del Prefijo REX con**  **gpr2:8..15** : En el código máquina, el byte alto gpr2:8..15 (DH) no puede combinarse dentro de una instrucción que contenga un prefijo REX. Si una instrucción requiere prefijo REX (por ejemplo, para direccionar gpr8–gpr15), la referencia a gpr2:8..15 es rechazada por el hardware.

#### 3\. Backend: Usos Implícitos del Hardware

Aunque en el código fuente gpr2 se expresa de forma ortogonal, el microprocesador exige su uso obligatorio en operaciones clave:

* **Multiplicación y División de Doble Ancho (**  **MUL**  **,**  **IMUL**  **,**  **DIV**  **,**  **IDIV**  **)** :  
* En multiplicaciones no signadas o signadas de 64 bits, el resultado de 128 bits se deposita en el par  **gpr2:gpr0**  (RDX:RAX), donde gpr2 contiene los 64 bits más significativos.  
* En divisiones de 64 bits, el dividendo de 128 bits debe cargarse en el par  **gpr2:gpr0** , y tras la ejecución, el cociente queda en gpr0 y el residuo (resto) en  **gpr2** .  
* **Extensión de Signo (**  **CQO**  **)** :  
* La instrucción CQO toma el valor de 64 bits de gpr0 (RAX) y extiende su bit de signo sobre todo el registro  **gpr2**  (RDX), preparando el par gpr2:gpr0 para la división signada.  
* **Direccionamiento de Puertos I/O Variables (**  **IN**  **,**  **OUT**  **)** :  
* Cuando las instrucciones de entrada/salida de hardware IN y OUT especifican un puerto dinamizado por registro (puerto superior a 255), el número de puerto de 16 bits debe precargarse obligatoriamente en  **gpr2:16**  (DX).  
* **Registros de Control y Estado del Sistema (**  **RDMSR**  **,**  **WRMSR**  **,**  **RDTSC**  **,**  **CPUID**  **)** :  
* **RDMSR**  **y**  **WRMSR** : Las lecturas y escrituras en registros MSR (Model-Specific Registers) transfieren el valor de 64 bits dividiéndolo entre  **gpr2:32**  (bits superiores 63..32) y  **gpr0:32**  (bits inferiores 31..0).  
* **RDTSC**  **/**  **RDTSCP** : La lectura del contador de sellado de tiempo ( *Time Stamp Counter* ) deposita los 32 bits superiores en  **gpr2:32**  y los 32 inferiores en gpr0:32.  
* **CPUID** : Retorna información sobre las capacidades de la CPU en los registros gpr0, gpr1,  **gpr2**  y gpr3.

#### 4\. Backend: Convención de Llamadas (ABI)

Las convenciones de interfaz binaria de aplicaciones (ABI) asignan a gpr2 responsabilidades específicas en las llamadas a funciones:

* **System V AMD64 ABI (Linux, macOS, BSD)** :  
* **Paso de Parámetros** : gpr2 se utiliza para transmitir el  **tercer argumento**  de tipo entero o puntero.  
* **Valor de Retorno Secundario** : En funciones que retornan estructuras o enteros de 128 bits, gpr2 contiene la mitad superior del valor retornado (gpr2:gpr0).  
* **Microsoft x64 Calling Convention (Windows)** :  
* **Paso de Parámetros** : gpr2 se utiliza para transmitir el  **segundo argumento**  de tipo entero o puntero.

#### 5\. Resumen de Integración del Compilador

Componente,Capa de Arquitectura,Responsabilidad  
Analizador Sintáctico (Parser),Frontend,"Procesa gpr2, gpr2:32, gpr2:16, gpr2:8 y gpr2:8..15 como operandos ortogonales."  
Codificador de Instrucciones,Backend,Traduce gpr2 al índice binario 010 y emite prefijos REX según el ancho de operando.  
Generador de Código (IR to ASM),Backend,"Asigna gpr2 implícitamente en divisiones, residuos, operaciones de puertos I/O y pasaje de argumentos de ABI."  
