### Especificación Técnica y Funcional del Registro gpr7 (RDI) en Arquitectura x64

El diseño de un ensamblador y compilador moderno para la arquitectura de 64 bits exige una demarcación clara entre la sintaxis expuesta al programador ( **Frontend** ) y la traducción de código máquina junto con los comportamientos físicos del procesador ( **Backend** ). Dentro del conjunto de registros de propósito general, la notación  **gpr7**  sustituye al registro histórico denominado  **RDI**  ( *Destination Index* , o sus variantes EDI, DI, DIL).  
Este documento establece la especificación formal de gpr7, cubriendo su modelo de subregistros, reglas de codificación binaria, restricciones de silicio, funciones implícitas de hardware y comportamiento en las principales convenciones de llamada (ABI).

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

En la sintaxis unificada de 64 bits, los 16 registros de propósito general se direccionan mediante el índice gpr0 a gpr15. El acceso a subcampos de diferentes anchos de palabra se realiza mediante el modificador explícito :ancho.

##### 1.1 Tabla de Accesos y Subregistros de gpr7

Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits,Validez Sintáctica  
gpr7  (o gpr7:64),64 bits,RDI,Registro completo de 64 bits (bits 63..0).,Válido  
gpr7:32,32 bits,EDI,Porción inferior de 32 bits (bits 31..0).,Válido  
gpr7:16,16 bits,DI,Porción inferior de 16 bits (bits 15..0).,Válido  
gpr7:8,8 bits,DIL,Byte inferior (bits 7..0).,Válido  
gpr7:8..15,8 bits,AH/BH (Inexistente),Intentar acceder a bits 15..8 mediante notación de byte alto.,Inválido (Error Estático)

##### 1.2 Regla Sintáctica sobre el Byte Alto (gpr7:8..15)

A diferencia de los primeros cuatro registros (gpr0 a gpr3), la arquitectura x64 no posee físicamente un subregistro de byte alto direccionable para gpr7. El analizador léxico/sintáctico ( *parser* ) del compilador debe rechazar explícitamente cualquier intento de usar gpr7:8..15 y emitir un error de compilación en tiempo de análisis sintáctico.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

La capa del generador de código traduce las instrucciones escritas con gpr7 a bytes binarios ejecutables por el núcleo del procesador.

##### 2.1 Codificación Binaria Interna

En el código máquina de la arquitectura x64, dentro de los campos reg o r/m del byte ModR/M (y en la estructura SIB), el registro gpr7 se codifica mediante el valor binario de 3 bits  **111**  (7 en decimal).

##### 2.2 Reglas de Modificación de Bits en Silicio

Al ejecutar operaciones sobre las distintas porciones de gpr7, la Unidad Aritmético-Lógica (ALU) y el archivo de registros físicos ( *Physical Register File* ) aplican las siguientes reglas:

1. **Escritura en**  **gpr7:32**  **(32 bits)** : Al escribir un resultado en gpr7:32, el procesador  **extiende automáticamente a cero**  los 32 bits superiores (bits 63..32) del registro de 64 bits.  
2. **Escritura en**  **gpr7:16**  **o**  **gpr7:8**  **(16 y 8 bits)** : Las operaciones de 16 y 8 bits  **preservan intactos**  los bits superiores no modificados (48 bits superiores para 16 bits y 56 bits superiores para 8 bits).  
3. **Requerimiento del Prefijo REX** : El acceso al byte bajo gpr7:8 (DIL) requiere obligatoriamente que la instrucción incluya un prefijo  **REX**  en el código máquina, lo cual inhabilita simultáneamente la capacidad de direccionar bytes altos (AH, BH, CH, DH).

#### 3\. Usos Implícitos en la Arquitectura de Instrucciones

Aunque gpr7 es un registro de propósito general ortogonal para operaciones aritméticas y lógicas, la microarquitectura x64 le asigna roles obligatorios e implícitos en operaciones de cadena y bloques de memoria.

##### 3.1 Puntero de Destino en Operaciones de Cadena ( *Destination Index* )

En las instrucciones de manipulaciones masivas de memoria, gpr7 actúa como el puntero de dirección de destino ( *Destination Index* ):

* **STOS**  **/**  **STOSQ**  **/**  **STOSD** : Almacena el contenido de gpr0 (RAX/EAX/AX/AL) en la dirección de memoria apuntada por gpr7 (RDI), incrementando o decrementando gpr7 según el valor de la bandera de dirección DF ( *Direction Flag* ).  
* **MOVS**  **/**  **MOVSQ**  **/**  **MOVSD** : Transfiere datos desde la dirección fuente en gpr6 (RSI) hacia la dirección destino en gpr7 (RDI).  
* **SCAS**  **/**  **SCASQ**  **/**  **SCASD** : Compara el valor contenido en gpr0 con el dato ubicado en la dirección de memoria apuntada por gpr7.  
* **CMPS** : Compara el bloque de memoria apuntado por gpr6 con el bloque apuntado por gpr7.

Cuando estas instrucciones se combinan con el prefijo de repetición REP / REPE / REPNE, el registro gpr1 (RCX) actúa como contador de iteraciones mientras gpr7 avanza o retrocede automáticamente en la memoria.

#### 4\. Rol en Convenciones de Llamadas (ABI)

El comportamiento de gpr7 al invocar funciones presenta una divergencia fundamental entre los principales sistemas operativos de 64 bits.

##### 4.1 System V AMD64 ABI (Linux, macOS, BSD, Solaris)

* **Primer Argumento Entero / Puntero** : gpr7 es el registro asignado prioritariamente para transferir el  **primer parámetro**  de una función.  
* **Clasificación de Preservación** : Es un registro  **volátil (**  ***Caller-Saved***  **)** . La función llamada puede modificar libremente gpr7 sin estar obligada a restaurar su valor original antes de retornar.

##### 4.2 Microsoft x64 ABI (Windows)

* **Pasaje de Parámetros** : gpr7  **no se utiliza**  para la transferencia de los primeros parámetros (Windows utiliza gpr1, gpr2, gpr8 y gpr9).  
* **Clasificación de Preservación** : Es un registro  **no volátil (**  ***Callee-Saved***  **)** . Si una función modifica el contenido de gpr7, está obligada por contrato de ABI a preservar su valor en la pila y restaurarlo antes de ejecutar la instrucción RET.

#### 5\. Matriz Resumen de gpr7 para el Compilador

Dimensión,Especificación de gpr7  
Identificador Sintáctico,"gpr7 (64-bit), gpr7:32, gpr7:16, gpr7:8."  
Opción Inválida,gpr7:8..15 (Genera error sintáctico estático).  
Nombre Tradicional,RDI / EDI / DI / DIL.  
Código Binario (ModR/M),111 (Decimal 7).  
Comportamiento en 32-bit,Extensión a cero automática en bits 63..32.  
Rol Implícito de Hardware,"Puntero a destino en instrucciones de cadena (STOS, MOVS, SCAS, CMPS)."  
System V ABI (Linux/macOS),1.er argumento de función. Registro volátil ( Caller-Saved ).  
Windows x64 ABI,Registro no volátil ( Callee-Saved ). Preservación obligatoria en pila.  
